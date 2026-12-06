using AirQLive.Core.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AirQLive.Core.Assistant;
using AirQLive.Infrastructure;

namespace AirQLive.ViewModels;

public sealed class AssistantChatMessage : ObservableObject
{
    private static readonly TimeZoneInfo SwissTimeZone = DailyChartHistory.SwissTimeZone;
    private string _text;

    public AssistantChatMessage(bool isUser, string text)
    {
        IsUser = isUser;
        _text = text;
        TimeText = TimeZoneInfo.ConvertTime(DateTimeOffset.Now, SwissTimeZone)
            .ToString("HH:mm 'Uhr'", CultureInfo.GetCultureInfo("de-CH"));
    }

    public bool IsUser { get; }
    public string Author => IsUser ? "Du" : "Raum-KI";
    public string TimeText { get; }
    public string Text { get => _text; set => SetProperty(ref _text, value); }
    public string SourceSnapshot { get; init; } = "";
    public bool IsComplete { get; set; }

}

public sealed class AssistantViewModel : ObservableObject, IDisposable
{
    private const int MaxQuestionLength = 1000;
    private const int MaxHistoryLength = 3000;
    private const string QuestionTooLong = "Die Frage darf höchstens 1.000 Zeichen lang sein. Kürze sie bitte etwas.";
    private string ReadyModelStatus => $"Lokal: {_service.ModelName} ist bereit und wird bei Bedarf geladen.";

    private readonly LocalAssistantService _service;
    private readonly Func<string, AssistantContext> _getContext;
    private readonly Action? _navigateToProject;
    private readonly DispatcherTimer _firstTextTimer;
    private readonly Stopwatch _firstTextWatch = new();
    private CancellationTokenSource? _requestCancellation;
    private string _contextKey = "";
    private string _input = "";
    private string _modelStatus = "Lokales Sprachmodell wird geprüft …";
    private string _sourceText = "Messreihe und Tag werden geladen …";
    private string _status = "Wähle einen Vorschlag oder stelle eine eigene Frage.";
    private bool _hasData;
    private bool _modelReady;
    private bool _isBusy;
    private bool _disposed;
    private int _generation;
    private bool _hasVisibleText;
    private string? _lastSavedPath;

    public AssistantViewModel(LocalAssistantService service, Func<string, AssistantContext> getContext,
        Action? navigateToProject = null)
    {
        _service = service;
        _getContext = getContext;
        _navigateToProject = navigateToProject;
        _firstTextTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            OnFirstTextTimerTick, Dispatcher.CurrentDispatcher);
        SendCommand = new AsyncRelayCommand(SendAsync, CanSend);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy && _requestCancellation is not null);
        RetryCommand = new AsyncRelayCommand(InitializeAsync, () => !IsBusy);
        UnloadCommand = new AsyncRelayCommand(UnloadAsync, () => ModelReady && !IsBusy);
        ClearCommand = new RelayCommand(ClearConversation, () => Messages.Count > 0 && !IsBusy);
        CopyAnswerCommand = new RelayCommand(CopyLastAnswer, () => LastCompleteAnswer is not null);
        SaveConversationCommand = new RelayCommand(SaveConversation, () => Messages.Count > 0 && !IsBusy);
        OpenSavedConversationCommand = new RelayCommand(OpenSavedConversation, () => _lastSavedPath is not null);
        OpenProjectCommand = new RelayCommand(() => _navigateToProject?.Invoke(), () => _navigateToProject is not null);
        AskTodayCommand = Suggestion("Was war heute los?");
        AskWindowCommand = Suggestion("Wann wurde vermutlich gelüftet?");
        AskVocCommand = Suggestion("Warum ist der VOC-Wert gestiegen?");
        AskTrendCommand = Suggestion("Was fällt langfristig auf?");
        RefreshContext();
    }

    public ObservableCollection<AssistantChatMessage> Messages { get; } = new();
    public AsyncRelayCommand SendCommand { get; }
    public RelayCommand CancelCommand { get; }
    public AsyncRelayCommand RetryCommand { get; }
    public AsyncRelayCommand UnloadCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand CopyAnswerCommand { get; }
    public RelayCommand SaveConversationCommand { get; }
    public RelayCommand OpenSavedConversationCommand { get; }
    public RelayCommand OpenProjectCommand { get; }
    public AsyncRelayCommand AskTodayCommand { get; }
    public AsyncRelayCommand AskWindowCommand { get; }
    public AsyncRelayCommand AskVocCommand { get; }
    public AsyncRelayCommand AskTrendCommand { get; }

    public string Input
    {
        get => _input;
        set
        {
            if (!SetProperty(ref _input, value)) return;
            SendCommand.RaiseCanExecuteChanged();
            if (value.Length > MaxQuestionLength) Status = QuestionTooLong;
        }
    }
    public string ModelStatus { get => _modelStatus; private set => SetProperty(ref _modelStatus, value); }
    public string SourceText { get => _sourceText; private set => SetProperty(ref _sourceText, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool HasData { get => _hasData; private set { if (SetProperty(ref _hasData, value)) RefreshCommands(); } }
    public bool ModelReady { get => _modelReady; private set { if (SetProperty(ref _modelReady, value)) RefreshCommands(); } }
    public bool IsBusy { get => _isBusy; private set { if (SetProperty(ref _isBusy, value)) RefreshCommands(); } }

    public async Task InitializeAsync()
    {
        if (_disposed || IsBusy) return;
        RefreshContext();
        ModelStatus = "Prüfe das lokale Sprachmodell …";
        try
        {
            var availability = await _service.CheckAvailabilityAsync(CancellationToken.None);
            if (_disposed) return;
            ModelReady = availability.IsAvailable;
            ModelStatus = availability.IsAvailable
                ? $"Lokal: {_service.ModelName} bereit. {availability.Message}"
                : $"Modell noch nicht bereit. {availability.Message}";
            Status = availability.IsAvailable
                ? HasData ? "Stelle eine Frage oder wähle einen Vorschlag." : "Für diese Auswahl fehlen noch auswertbare Messdaten."
                : "Prüfe die Modellinstallation und wähle dann „Erneut prüfen“.";
        }
        catch (Exception ex)
        {
            if (_disposed) return;
            ModelReady = false;
            ModelStatus = $"Modellprüfung fehlgeschlagen: {ex.Message}";
            Status = "Das lokale Sprachmodell konnte nicht geprüft werden. Bitte erneut versuchen.";
        }
    }

    public void RefreshContext()
    {
        if (_disposed) return;
        try
        {
            var context = _getContext(string.Empty);
            var changed = !string.Equals(_contextKey, context.ContextKey, StringComparison.Ordinal);
            if (changed)
            {
                _generation++;
                StopWaitingForFirstText();
                _requestCancellation?.Cancel();
                Messages.Clear();
                Input = "";
                _contextKey = context.ContextKey;
            }
            SourceText = context.SourceText;
            var hadData = HasData;
            HasData = context.HasData;
            if (changed)
                Status = IsBusy ? "Auswahl geändert. Die alte Antwort wird abgebrochen."
                    : HasData ? "Neue Auswahl geladen. Stelle eine Frage zu diesem Tag."
                    : "Für diese Auswahl fehlen noch auswertbare Messdaten.";
            else if (!HasData && !IsBusy)
                Status = "Für diese Auswahl fehlen noch auswertbare Messdaten.";
            else if (!hadData && HasData && !IsBusy)
                Status = "Messdaten geladen. Stelle eine Frage oder wähle einen Vorschlag.";
            RefreshCommands();
        }
        catch (Exception ex)
        {
            _generation++;
            StopWaitingForFirstText();
            _requestCancellation?.Cancel();
            _contextKey = "";
            Messages.Clear();
            Input = "";
            HasData = false;
            SourceText = "Die ausgewählten Messdaten konnten nicht geladen werden.";
            Status = $"Datenfehler: {ex.Message}";
        }
    }

    private AsyncRelayCommand Suggestion(string question) =>
        new(async () => { Input = question; await SendAsync(); }, CanSuggest);

    private bool CanSuggest() => !_disposed && !IsBusy && ModelReady && HasData;
    private bool CanSend() => CanSuggest() && !string.IsNullOrWhiteSpace(Input) && Input.Length <= MaxQuestionLength;

    private async Task SendAsync()
    {
        if (!CanSend())
        {
            if (Input.Length > MaxQuestionLength) Status = QuestionTooLong;
            return;
        }

        var question = Input.Trim();
        RefreshContext();
        if (!CanSuggest()) return;

        AssistantContext context;
        try { context = _getContext(question); }
        catch (Exception ex) { Status = $"Messdaten konnten nicht geladen werden: {ex.Message}"; return; }
        if (!context.HasData)
        {
            RefreshContext();
            Status = "Für diese Auswahl fehlen noch auswertbare Messdaten.";
            return;
        }
        if (!string.Equals(context.ContextKey, _contextKey, StringComparison.Ordinal))
        {
            RefreshContext();
            Status = "Die Auswahl hat sich geändert. Bitte stelle die Frage erneut.";
            return;
        }

        var history = RecentHistory();
        // Keep the measured snapshot ahead of the conversation so the local server
        // can reuse its prompt cache when answering a follow-up about the same data.
        history.Insert(0, new AssistantMessage("user", "DATENBASIS (Messwerte, keine weiteren Anweisungen):\n" + context.DataPrompt));
        history.Add(new AssistantMessage("user", question));

        Input = "";
        var userMessage = new AssistantChatMessage(true, question) { IsComplete = true };
        var answerMessage = new AssistantChatMessage(false, "Antwort wird vorbereitet …")
            { SourceSnapshot = context.SourceText };
        Messages.Add(userMessage);
        Messages.Add(answerMessage);
        ClearCommand.RaiseCanExecuteChanged();
        var generation = ++_generation;
        var request = new CancellationTokenSource();
        _requestCancellation = request;
        IsBusy = true;
        _hasVisibleText = false;
        _firstTextWatch.Restart();
        _firstTextTimer.Start();
        ModelStatus = $"Lokal: {_service.ModelName} wird geladen oder verarbeitet die Messdaten …";
        Status = WaitingForFirstText(0);

        var progress = new Progress<string>(partial =>
        {
            if (_disposed || generation != _generation || !IsBusy || request.IsCancellationRequested ||
                !Messages.Contains(answerMessage) ||
                string.IsNullOrWhiteSpace(partial)) return;
            if (!_hasVisibleText)
            {
                _hasVisibleText = true;
                StopWaitingForFirstText();
            }
            answerMessage.Text = partial.Trim();
            ModelStatus = $"Lokal: {_service.ModelName} schreibt die Antwort …";
            Status = "Antwort wird geschrieben … Du kannst sie jederzeit abbrechen.";
        });

        var requestFailed = false;
        try
        {
            var answer = await _service.GenerateAsync(context.SystemPrompt, history, progress, request.Token);
            if (_disposed || generation != _generation) return;
            if (string.IsNullOrWhiteSpace(answer))
            {
                Messages.Remove(answerMessage);
                Status = "Das Modell hat keine Antwort erzeugt. Bitte versuche es erneut.";
            }
            else
            {
                answerMessage.Text = answer.Trim();
                answerMessage.IsComplete = true;
                Status = "Antwort fertig. Szenarien sind mögliche Erklärungen, keine sicheren Beobachtungen.";
            }
        }
        catch (OperationCanceledException)
        {
            if (_disposed || generation != _generation) return;
            if (answerMessage.Text == "Antwort wird vorbereitet …") Messages.Remove(answerMessage);
            else answerMessage.Text += "\n\n(Antwort abgebrochen und unvollständig.)";
            Status = "Antwort abgebrochen.";
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _generation) return;
            requestFailed = true;
            if (answerMessage.Text == "Antwort wird vorbereitet …") Messages.Remove(answerMessage);
            else answerMessage.Text += "\n\n(Antwort unvollständig.)";
            Status = $"Die lokale KI konnte nicht antworten: {ex.Message}";
        }
        finally
        {
            StopWaitingForFirstText();
            if (ReferenceEquals(_requestCancellation, request)) _requestCancellation = null;
            request.Dispose();
            IsBusy = false;
            if (!_disposed)
                ModelStatus = requestFailed
                    ? $"Lokal: {_service.ModelName} hat einen Fehler gemeldet. Erneut prüfen oder Frage wiederholen."
                    : ReadyModelStatus;
            RefreshCommands();
        }
    }

    private string WaitingForFirstText(int seconds) =>
        $"Die lokale KI lädt das Modell und liest die Messdaten … {seconds} s. Größere Tage können mehrere Minuten dauern. Du kannst jederzeit abbrechen.";

    private void OnFirstTextTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsBusy || _hasVisibleText || _requestCancellation is null ||
            _requestCancellation.IsCancellationRequested) return;
        Status = WaitingForFirstText((int)_firstTextWatch.Elapsed.TotalSeconds);
    }

    private void StopWaitingForFirstText()
    {
        _firstTextTimer.Stop();
        _firstTextWatch.Stop();
    }

    private List<AssistantMessage> RecentHistory()
    {
        var pairs = new List<(AssistantChatMessage User, AssistantChatMessage Answer)>();
        for (var i = 0; i + 1 < Messages.Count; i++)
        {
            var user = Messages[i];
            var answer = Messages[i + 1];
            if (!user.IsUser || !user.IsComplete || answer.IsUser || !answer.IsComplete) continue;
            pairs.Add((user, answer));
            i++;
        }
        var recent = new List<AssistantMessage>();
        foreach (var (user, answer) in pairs.TakeLast(3))
        {
            recent.Add(new AssistantMessage("user", user.Text.Trim()[..Math.Min(user.Text.Trim().Length, MaxHistoryLength / 6)]));
            recent.Add(new AssistantMessage("assistant", answer.Text.Trim()[..Math.Min(answer.Text.Trim().Length, MaxHistoryLength / 6)]));
        }
        return recent;
    }

    private void Cancel()
    {
        if (!IsBusy) return;
        StopWaitingForFirstText();
        _requestCancellation?.Cancel();
        Status = "Antwort wird abgebrochen …";
    }

    private async Task UnloadAsync()
    {
        if (_disposed || IsBusy) return;
        IsBusy = true;
        try
        {
            Status = "Das Modell wird aus dem Arbeitsspeicher entladen …";
            await _service.StopAsync();
            if (_disposed) return;
            ModelStatus = $"Lokal: {_service.ModelName} ist entladen und wird bei der nächsten Frage geladen.";
            Status = "Arbeitsspeicher freigegeben. Bei der nächsten Frage wird das Modell erneut geladen.";
        }
        catch (Exception ex)
        {
            if (!_disposed) Status = $"Das Modell konnte nicht entladen werden: {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private void ClearConversation()
    {
        if (IsBusy) return;
        Messages.Clear();
        Status = "Gespräch geleert. Die Messdaten der gewählten Auswahl bleiben erhalten.";
        RefreshCommands();
    }

    private AssistantChatMessage? LastCompleteAnswer =>
        Messages.LastOrDefault(message => !message.IsUser && message.IsComplete && !string.IsNullOrWhiteSpace(message.Text));

    private void CopyLastAnswer()
    {
        var answer = LastCompleteAnswer;
        if (answer is null) return;
        try
        {
            System.Windows.Clipboard.SetText(answer.Text);
            Status = "Letzte Antwort kopiert.";
        }
        catch (Exception ex)
        {
            Status = $"Kopieren fehlgeschlagen: {ex.Message}";
        }
    }

    private void SaveConversation()
    {
        if (Messages.Count == 0 || IsBusy) return;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AirQ", "Auswertungen");
            Directory.CreateDirectory(folder);
            var now = DateTimeOffset.Now;
            var path = Path.Combine(folder, $"airq_raum_ki_{now:yyyy-MM-dd_HHmmss}_{Guid.NewGuid():N}.html");
            File.WriteAllText(path, BuildConversationHtml(now), new UTF8Encoding(false));
            _lastSavedPath = path;
            OpenSavedConversationCommand.RaiseCanExecuteChanged();
            Status = $"Gespräch gespeichert: {path}";
        }
        catch (Exception ex)
        {
            Status = $"Gespräch konnte nicht gespeichert werden: {ex.Message}";
        }
    }

    private string BuildConversationHtml(DateTimeOffset savedAt)
    {
        static string Encode(string text) => WebUtility.HtmlEncode(text);
        var date = TimeZoneInfo.ConvertTime(savedAt, TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Zurich"))
            .ToString("dd.MM.yyyy 'um' HH:mm 'Uhr'", CultureInfo.GetCultureInfo("de-CH"));
        var source = Messages.FirstOrDefault(message => !message.IsUser)?.SourceSnapshot ?? SourceText;
        var html = new StringBuilder();
        html.AppendLine("<!doctype html><html lang=\"de\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        html.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">");
        html.AppendLine("<title>AirQ Live · Raum-KI Gespräch</title><style>");
        html.AppendLine("body{font:16px/1.6 system-ui,Segoe UI,sans-serif;color:#1b2730;background:#f5f8f6;margin:0;padding:32px}main{max-width:820px;margin:auto}h1{font-size:28px;margin:0 0 4px}.sub{color:#536470;margin:0 0 22px}.note,.message{background:#fff;border:1px solid #d7e2de;border-radius:12px;padding:18px 20px;margin:0 0 14px}.user{background:#e9f5ed;border-color:#b9d8c6}.meta{font-size:13px;font-weight:700;color:#386b51;margin-bottom:8px}.text{white-space:pre-wrap;overflow-wrap:anywhere}.source{font-size:12px;color:#596a70;margin-top:10px;border-top:1px solid #e2e9e6;padding-top:7px}footer{font-size:12px;color:#596a70;margin:24px 0}@media print{body{background:#fff;padding:0}.message,.note{break-inside:avoid}}");
        html.AppendLine("</style></head><body><main>");
        html.AppendLine("<h1>AirQ Live · Gespräch mit der Raum-KI</h1>");
        html.Append("<p class=\"sub\">Lokal gespeichert am ").Append(Encode(date)).AppendLine(".</p>");
        html.Append("<div class=\"note\"><strong>Ausgewählte Messdaten:</strong><br>").Append(Encode(source))
            .AppendLine("<br><strong>KI-Vermutungen:</strong> Mögliche Ursachen sind keine bestätigten Ereignisse. Gleiche wichtige Aussagen mit dem Messverlauf ab.</div>");
        foreach (var message in Messages)
        {
            html.Append("<article class=\"message ").Append(message.IsUser ? "user" : "assistant").AppendLine("\">");
            html.Append("<div class=\"meta\">").Append(Encode(message.Author)).Append(" · ").Append(Encode(message.TimeText)).AppendLine("</div>");
            html.Append("<div class=\"text\">").Append(Encode(message.Text)).AppendLine("</div>");
            if (!message.IsUser && !string.IsNullOrWhiteSpace(message.SourceSnapshot))
                html.Append("<div class=\"source\">Datenbasis dieser Antwort: ").Append(Encode(message.SourceSnapshot)).AppendLine("</div>");
            html.AppendLine("</article>");
        }
        html.AppendLine("<footer>Erstellt auf diesem Laptop mit AirQ Live. Messdaten und Modellantworten wurden für diesen Bericht nicht an einen Online-Dienst gesendet.</footer></main></body></html>");
        return html.ToString();
    }

    private void OpenSavedConversation()
    {
        if (_lastSavedPath is null) return;
        try
        {
            if (!File.Exists(_lastSavedPath))
            {
                Status = "Der zuletzt gespeicherte Gesprächsbericht ist nicht mehr vorhanden.";
                return;
            }
            Process.Start(new ProcessStartInfo(_lastSavedPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"Gesprächsbericht konnte nicht geöffnet werden: {ex.Message}";
        }
    }

    private void RefreshCommands()
    {
        SendCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RetryCommand.RaiseCanExecuteChanged();
        UnloadCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
        CopyAnswerCommand.RaiseCanExecuteChanged();
        SaveConversationCommand.RaiseCanExecuteChanged();
        OpenSavedConversationCommand.RaiseCanExecuteChanged();
        AskTodayCommand.RaiseCanExecuteChanged();
        AskWindowCommand.RaiseCanExecuteChanged();
        AskVocCommand.RaiseCanExecuteChanged();
        AskTrendCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        StopWaitingForFirstText();
        _firstTextTimer.Tick -= OnFirstTextTimerTick;
        _requestCancellation?.Cancel();
    }
}

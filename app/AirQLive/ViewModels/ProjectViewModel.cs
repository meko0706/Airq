using AirQLive.Core.Services;
using System.Diagnostics;
using System.Collections.ObjectModel;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using AirQLive.Core.Research;
using AirQLive.Core.Assistant;
using AirQLive.Infrastructure;

namespace AirQLive.ViewModels;

public sealed record ProjectAlert(string Time, string Explanation, string PossibleEvent, string RuleStatus,
    string LearnedComparison = "", string Alternative = "", string Support = "");
public sealed record ProjectDayMetric(DayMetricSummary Metric, string Accent, string Icon)
{
    public override string ToString() => $"{Metric.Name} · {Metric.Unit}";
}
public sealed record ProjectMinuteRow(string Time, string Co2, string Pm25, string Pm10, string Voc,
    string Temperature, string Humidity, string Quality, string Rule, string Ai)
{
    public override string ToString() => $"{Time} · {Quality}";
}

public sealed class ProjectViewModel : ObservableObject, IDisposable
{
    private static readonly TimeZoneInfo SwissTimeZone = DailyChartHistory.SwissTimeZone;
    private static string Clock(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, SwissTimeZone).ToString("HH:mm");

    private readonly Func<string> _dataDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DispatcherTimer _timer;
    private bool _disposed;
    private bool _busy;
    private bool _started;
    private bool _refreshingSeries;
    private bool _rerunRequested;
    private bool _followToday = true;
    private int _selectionVersion;
    private DateTime _lastRun = DateTime.MinValue;
    private string _status = "Tagesauswertung wird vorbereitet …";
    private string _summary = "Noch keine Auswertung geladen.";
    private string _dataQualitySummary = "Die Datenqualität wird mit der Tagesauswertung geprüft.";
    private string _dataQualityDetails = "";
    private string _modelStatus = "Lernphase noch nicht ausgewertet.";
    private string _comparison = "Der Vergleich wird aus den Messwerten berechnet.";
    private string _aiSimpleStatus = "Die KI-Auswertung wird geladen …";
    private string _aiComparison = "Es liegen noch keine Ergebnisse für diesen Tag vor.";
    private string _aiEvidence = "Die KI schlägt mögliche Szenarien aus dem Messmuster vor. Eine Ursache kann sie nicht sicher erkennen.";
    private string _aiRecentStatus = "Noch keine Hinweise für diesen Tag geladen.";
    private LocalDayAnalysisService? _localDayService;
    private LocalAnalysisSnapshot? _localSnapshot;
    private LocalAnalysisSnapshot? _localAnalysisSnapshot;
    private LocalDayInterpretation? _localInterpretation;
    private LocalAnalysisSnapshot? _localInterpretationSnapshot;
    private CancellationTokenSource? _localCacheCancellation;
    private CancellationTokenSource? _localAnalysisCancellation;
    private int _localGeneration;
    private bool _localAvailable;
    private bool _localAnalysisBusy;
    private string _localAnalysisStatus = "Die lokale Tagesdeutung wird vorbereitet.";
    private string _localAnalysisText = "Lass dir den gemessenen Tagesverlauf erklären – mit möglichen Abläufen und anderen Erklärungen.";
    private string _localAnalysisSource = "Die Grundlage erscheint, sobald die Tagesauswertung geladen ist.";
    private string _localAnalysisStand = "Noch keine lokale Tagesdeutung erstellt.";
    private string _nativeSourceStamp = "";
    private sealed record LocalAnalysisSnapshot(AssistantContext Context, string Identity, string SourceStamp,
        string DataDirectory, DateOnly Day, string SeriesId, int SelectionVersion);
    public ObservableCollection<ProjectAlert> RecentAlerts { get; } = new();
    private DayAnalysisPresentation? _dayAnalysis;
    private IReadOnlyList<EvaluatedMinute> _analysisMinutes = [];
    private IReadOnlyList<ProjectDayMetric> _dayMetrics = [];
    private IReadOnlyList<ProjectMinuteRow> _minuteRows = [];
    private DayAnalysisEvent? _selectedDayEvent;
    private string _analysisStand = "Noch keine Tagesauswertung geladen.";
    private string _recentDaysSummary = "";
    public string RecentDaysSummary { get => _recentDaysSummary; private set => SetProperty(ref _recentDaysSummary, value); }
    public DayAnalysisPresentation? DayAnalysis { get => _dayAnalysis; private set => SetProperty(ref _dayAnalysis, value); }
    public IReadOnlyList<EvaluatedMinute> AnalysisMinutes { get => _analysisMinutes; private set => SetProperty(ref _analysisMinutes, value); }
    public IReadOnlyList<ProjectDayMetric> DayMetrics { get => _dayMetrics; private set => SetProperty(ref _dayMetrics, value); }
    public IReadOnlyList<ProjectMinuteRow> MinuteRows { get => _minuteRows; private set => SetProperty(ref _minuteRows, value); }
    public string AnalysisStand { get => _analysisStand; private set => SetProperty(ref _analysisStand, value); }
    public string DayEventSummary => DayAnalysis is null ? "Die Auswertung wird mit deiner Auswahl geladen."
        : DayAnalysis.Events.Count == 0 ? "Keine auffälligen Zeiträume für diese Auswahl. Hinweise zum Tagesverlauf stehen darunter."
        : $"{DayAnalysis.Events.Count} {(DayAnalysis.Events.Count == 1 ? "Zeitraum" : "Zeiträume")} · chronologisch. Wähle einen Eintrag für die Erklärung und die Markierung in den Kurven.";
    public bool HasSelectedDayEvent => SelectedDayEvent is not null;
    public bool HasDayEvents => DayAnalysis?.Events.Count > 0;
    public bool HasDayObservations => DayAnalysis?.Observations.Count > 0;
    public DateTimeOffset? SelectedEventStart => SelectedDayEvent?.Start;
    public DateTimeOffset? SelectedEventEnd => SelectedDayEvent?.End;
    public string ChartSelectionText => SelectedDayEvent is { } item
        ? $"Markiert: {item.TimeText}. Die Kurven zeigen weiterhin den ganzen aufgezeichneten Tag."
        : "Gesamter aufgezeichneter Tag. Fahre mit der Maus über eine Kurve, um einen Minutenwert zu sehen.";
    public DayAnalysisEvent? SelectedDayEvent
    {
        get => _selectedDayEvent;
        set
        {
            if (!SetProperty(ref _selectedDayEvent, value)) return;
            OnPropertyChanged(nameof(SelectedEventStart));
            OnPropertyChanged(nameof(SelectedEventEnd));
            OnPropertyChanged(nameof(HasSelectedDayEvent));
            OnPropertyChanged(nameof(ChartSelectionText));
            ClearChartSelectionCommand?.RaiseCanExecuteChanged();
        }
    }
    public RelayCommand ClearChartSelectionCommand { get; }
    private DateTime? _selectedDate = DateTime.Today;
    private string? _reportPath;
    private ResearchSeries? _selectedSeries;
    private string _newSeriesName = "";
    public ObservableCollection<ResearchSeries> Series { get; } = new();
    public ResearchSeries? SelectedSeries
    {
        get => _selectedSeries;
        set
        {
            if (value is null || !SetProperty(ref _selectedSeries, value)) return;
            OnPropertyChanged(nameof(SeriesStatus));
            OnPropertyChanged(nameof(ReportDirectory));
            ResetSelection();
        }
    }
    public string NewSeriesName
    {
        get => _newSeriesName;
        set
        {
            if (SetProperty(ref _newSeriesName, value)) StartSeriesCommand.RaiseCanExecuteChanged();
        }
    }
    public string SeriesStatus => SelectedSeries is not { } s ? "Messreihen werden geladen …"
        : (s.Start == DateTimeOffset.MinValue ? "Bisherige Messungen ohne festgelegten Standort" : $"Beginn: {s.Start:dd.MM.yyyy HH:mm:ss}")
            + (s.End.HasValue ? $" · abgeschlossen: {s.End:dd.MM.yyyy HH:mm:ss}" : " · laufende Messreihe")
            + ". Nur Daten dieser Messreihe werden zum Lernen und Vergleichen verwendet.";
    private string ProjectDirectory => Path.Combine(_dataDirectory(), "Praxisprojekt");
    private void RefreshSeries(string? preferred = null, string? projectDirectory = null)
    {
        var all = ResearchSeriesStore.Load(projectDirectory ?? ProjectDirectory);
        var id = preferred ?? SelectedSeries?.Id;
        if (Series.SequenceEqual(all.AsEnumerable().Reverse()) && SelectedSeries?.Id == id) return;
        _refreshingSeries = true;
        try
        {
            Series.Clear();
            foreach (var item in all.AsEnumerable().Reverse()) Series.Add(item);
            SelectedSeries = Series.FirstOrDefault(x => x.Id == id) ?? Series.Single(x => x.End is null);
            OnPropertyChanged(nameof(SelectedSeries));
        }
        finally { _refreshingSeries = false; }
    }
    public ProjectViewModel(Func<string> dataDirectory)
    {
        _dataDirectory = dataDirectory;
        ClearChartSelectionCommand = new RelayCommand(() => SelectedDayEvent = null, () => !_disposed && SelectedDayEvent is not null);
        GenerateCommand = new AsyncRelayCommand(() => GenerateAsync(true), () => CanGenerate);
        AnalyzeLocallyCommand = new AsyncRelayCommand(AnalyzeLocallyAsync, () => CanAnalyzeLocally);
        CancelLocalAnalysisCommand = new RelayCommand(CancelLocalAnalysis, () => !_disposed && IsLocalAnalysisBusy);
        PreviousDayCommand = new RelayCommand(() => SelectedDate = (SelectedDate ?? Today).AddDays(-1),
            () => !_disposed && (SelectedDate ?? Today) > DateTime.MinValue.Date);
        TodayCommand = new RelayCommand(() => SelectedDate = Today, () => !_disposed && SelectedDate != Today);
        NextDayCommand = new RelayCommand(() => SelectedDate = (SelectedDate ?? Today).AddDays(1),
            () => !_disposed && SelectedDate is { } date && date < Today);
        OpenReportCommand = new RelayCommand(OpenReport, () => !_disposed && !IsBusy && _reportPath is not null);
        OpenFolderCommand = new RelayCommand(() =>
        {
            try { Directory.CreateDirectory(ReportDirectory); Process.Start(new ProcessStartInfo("explorer.exe", ReportDirectory) { UseShellExecute = true }); }
            catch (Exception ex) { Status = ex.Message; }
        });
        StartSeriesCommand = new AsyncRelayCommand(StartSeriesAsync,
            () => !_disposed && !IsBusy && !string.IsNullOrWhiteSpace(NewSeriesName) && NewSeriesName.Trim().Length <= 100);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += OnTick;
    }
    public string ReportDirectory => SelectedSeries is { } s ? ResearchSeriesStore.DirectoryFor(ProjectDirectory, s) : ProjectDirectory;
    public AsyncRelayCommand StartSeriesCommand { get; }
    private async Task StartSeriesAsync()
    {
        if (_disposed || IsBusy) return;
        IsBusy = true;
        Status = "Neue Messreihe wird angelegt …";
        var created = false;
        try
        {
            await _gate.WaitAsync();
            try
            {
                var next = ResearchSeriesStore.Start(ProjectDirectory, NewSeriesName, DateTimeOffset.Now);
                RefreshSeries(next.Id);
                SelectedDate = Today;
                NewSeriesName = "";
                created = true;
            }
            finally { _gate.Release(); }
        }
        catch (Exception ex) { Status = "Messreihe konnte nicht gestartet werden: " + ex.Message; }
        finally { IsBusy = false; }
        if (created) await GenerateAsync(true);
    }
    public AsyncRelayCommand GenerateCommand { get; }
    public AsyncRelayCommand AnalyzeLocallyCommand { get; }
    public RelayCommand CancelLocalAnalysisCommand { get; }
    public bool CanAnalyzeLocally => !_disposed && !IsBusy && !IsLocalAnalysisBusy && _localAvailable &&
        _localSnapshot is { Context.HasData: true } snapshot && IsCurrentLocalSnapshot(snapshot);
    public bool IsLocalAnalysisBusy
    {
        get => _localAnalysisBusy;
        private set
        {
            if (!SetProperty(ref _localAnalysisBusy, value)) return;
            RefreshLocalCommands();
        }
    }
    public string LocalAnalysisStatus { get => _localAnalysisStatus; private set => SetProperty(ref _localAnalysisStatus, value); }
    public string LocalAnalysisText { get => _localAnalysisText; private set => SetProperty(ref _localAnalysisText, value); }
    public string LocalAnalysisSource { get => _localAnalysisSource; private set => SetProperty(ref _localAnalysisSource, value); }
    public string LocalAnalysisStand { get => _localAnalysisStand; private set => SetProperty(ref _localAnalysisStand, value); }
    public string LocalAnalysisModel => _localInterpretation?.ModelName ?? _localDayService?.ModelName ?? "Kein lokales Modell eingerichtet";
    public string LocalAnalysisButtonText => _localInterpretation is null ? "Lokal auswerten" : "Aktualisieren";
    public RelayCommand PreviousDayCommand { get; }
    public RelayCommand TodayCommand { get; }
    public RelayCommand NextDayCommand { get; }
    public RelayCommand OpenReportCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public DateTime Today => DateTime.Today;
    public bool CanGenerate => !_disposed && !IsBusy && SelectedDate is { } date && date <= Today;
    public bool CanEditSeries => !_disposed && !IsBusy;
    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!SetProperty(ref _busy, value)) return;
            OnPropertyChanged(nameof(CanEditSeries));
            RefreshCommands();
        }
    }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public string DataQualitySummary { get => _dataQualitySummary; private set => SetProperty(ref _dataQualitySummary, value); }
    public string DataQualityDetails { get => _dataQualityDetails; private set => SetProperty(ref _dataQualityDetails, value); }
    public string ModelStatus { get => _modelStatus; private set => SetProperty(ref _modelStatus, value); }
    public string Comparison { get => _comparison; private set => SetProperty(ref _comparison, value); }
    public string AiSimpleStatus { get => _aiSimpleStatus; private set => SetProperty(ref _aiSimpleStatus, value); }
    public string AiComparison { get => _aiComparison; private set => SetProperty(ref _aiComparison, value); }
    public string AiEvidence { get => _aiEvidence; private set => SetProperty(ref _aiEvidence, value); }
    public string AiRecentStatus { get => _aiRecentStatus; private set => SetProperty(ref _aiRecentStatus, value); }
    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (!SetProperty(ref _selectedDate, value?.Date)) return;
            _followToday = value?.Date == Today;
            ResetSelection();
        }
    }
    private void ResetSelection()
    {
        _selectionVersion++;
        ResetLocalAnalysis();
        _reportPath = null;
        var hasValidDate = SelectedDate is { } date && date <= Today;
        Status = SelectedDate is null ? "Bitte einen Tag auswählen."
            : SelectedDate > Today ? "Bitte heute oder einen vergangenen Tag wählen."
            : IsBusy ? "Auswahl geändert. Dieser Tag wird als Nächstes geladen …" : "Tagesauswertung wird geladen …";
        Summary = "Noch keine Auswertung für diese Auswahl geladen.";
        DataQualitySummary = "Die Messabdeckung wird mit der Tagesauswertung geprüft.";
        DataQualityDetails = "";
        ModelStatus = "Noch kein Modellstatus für diese Auswahl geladen.";
        Comparison = "Der Vergleich wird mit der Tagesauswertung geladen.";
        AiSimpleStatus = hasValidDate ? "KI-Ergebnisse für diese Auswahl werden geladen …" : "Wähle einen Tag, um die KI-Auswertung zu sehen.";
        AiComparison = "Noch keine Ergebnisse für diese Auswahl geladen.";
        AiEvidence = "Die KI findet ungewöhnliche Messmuster. Mögliche Szenarien sind keine sicheren Ursachen.";
        AiRecentStatus = "Noch keine KI-Hinweise für diese Auswahl geladen.";
        RecentAlerts.Clear();
        ResetNativeAnalysis();
        RefreshCommands();
        if (!_started || _refreshingSeries || !hasValidDate) return;
        if (IsBusy) _rerunRequested = true;
        else _ = GenerateAsync(false);
    }
    private void RefreshCommands()
    {
        RefreshLocalCommands();
        ClearChartSelectionCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanGenerate));
        GenerateCommand.RaiseCanExecuteChanged();
        StartSeriesCommand.RaiseCanExecuteChanged();
        OpenReportCommand.RaiseCanExecuteChanged();
        PreviousDayCommand.RaiseCanExecuteChanged();
        TodayCommand.RaiseCanExecuteChanged();
        NextDayCommand.RaiseCanExecuteChanged();
    }
    public void Start()
    {
        if (_disposed || _started) return;
        _started = true;
        _timer.Start();
        _ = GenerateAsync(false);
    }
    // Call on the UI thread after assigning a validated data directory.
    public void DataDirectoryChanged()
    {
        if (_disposed) return;
        _lastRun = DateTime.MinValue;
        _refreshingSeries = true;
        try
        {
            // Series identities and report paths belong to their data directory.
            SetProperty(ref _selectedSeries, null, nameof(SelectedSeries));
            Series.Clear();
            OnPropertyChanged(nameof(SeriesStatus));
            OnPropertyChanged(nameof(ReportDirectory));
            ResetSelection();
        }
        finally { _refreshingSeries = false; }
        if (!_started) return;
        if (IsBusy)
        {
            _rerunRequested = true;
            Status = "Speicherordner geändert. Die neue Auswahl wird als Nächstes geladen …";
        }
        else _ = GenerateAsync(false);
    }
    private async void OnTick(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Today));
        RefreshCommands();
        if (_followToday && SelectedDate != Today) SelectedDate = Today;
        if (DateTime.Now - _lastRun >= TimeSpan.FromMinutes(5)) await GenerateAsync(false);
    }
    public async Task GenerateAsync(bool manual)
    {
        if (_disposed || IsBusy || (manual && !CanGenerate)) return;
        _rerunRequested = false;
        IsBusy = true;
        await _gate.WaitAsync();
        DateOnly? requestedDate = null;
        string? requestedSeriesId = null;
        string? requestedDataDirectory = null;
        var requestedSelectionVersion = _selectionVersion;
        try
        {
            requestedDataDirectory = _dataDirectory();
            var dataDirectory = requestedDataDirectory;
            var projectDirectory = Path.Combine(dataDirectory, "Praxisprojekt");
            RefreshSeries(projectDirectory: projectDirectory);
            var hasValidDate = SelectedDate is { } selectedDate && selectedDate <= Today;
            var active = Series.Single(s => s.End is null);
            // Keep today's learning and reports running even while the date field is empty.
            var date = DateOnly.FromDateTime(hasValidDate ? SelectedDate!.Value : Today);
            var selected = hasValidDate ? SelectedSeries! : active;
            requestedDate = date;
            requestedSeriesId = selected.Id;
            requestedSelectionVersion = _selectionVersion;
            var sourceStamp = LocalSourceStamp(dataDirectory);
            if (hasValidDate) Status = $"{date:dd.MM.yyyy} wird ausgewertet. Tagesberichte und Modell werden aktualisiert …";
            var report = await Task.Run(() =>
            {
                var data = ResearchAnalysis.ReadData(dataDirectory);
                var now = DateTimeOffset.Now;
                var today = DateOnly.FromDateTime(now.DateTime);
                (ResearchResult Result, string Path) Generate(ResearchSeries series, DateOnly forDay)
                {
                    var directory = ResearchSeriesStore.DirectoryFor(projectDirectory, series);
                    var model = ResearchReport.LoadModel(directory, forDay, currentOnly: true);
                    var result = ResearchAnalysis.Analyze(data.Rows, forDay, asOf: now, malformed: data.Malformed, series: series, frozenModel: model);
                    return (result, ResearchReport.Write(result, directory));
                }
                // Catch up in chronological order, keeping each saved daily model.
                foreach (var series in ResearchSeriesStore.Load(projectDirectory))
                {
                    var outputDirectory = ResearchSeriesStore.DirectoryFor(projectDirectory, series);
                    foreach (var day in data.Rows.Where(r => !r.Demo && series.Contains(r.Time))
                        .Select(r => DateOnly.FromDateTime(r.Time.DateTime)).Distinct().Order().Where(d => d < today || (d == today && series.End.HasValue)))
                    {
                        if (series.Id == selected.Id && day == date) continue;
                        var path = Path.Combine(outputDirectory, $"tagesbericht_{day:yyyy-MM-dd}.html");
                        var sourceFiles = Directory.GetFiles(dataDirectory, $"airq*{day:yyyy-MM-dd}*.csv");
                        if (ResearchReport.NeedsRefresh(path) || sourceFiles.Any(f => File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(path)))
                            Generate(series, day);
                    }
                }
                // Always update the current run, even while an archive is selected.
                if (date != today || selected.Id != active.Id) Generate(active, today);
                var chosenReport = Generate(selected, date);
                var history = AirQualityContextBuilder.BuildHistory(data.Rows, selected, date, now);
                return (chosenReport.Result, chosenReport.Path, History: history);
            });
            _lastRun = DateTime.Now;
            if (_disposed || SelectionChanged(requestedDate.Value, requestedSeriesId, requestedSelectionVersion, requestedDataDirectory))
            {
                return;
            }
            _reportPath = report.Path;
            var r = report.Result;
            UpdateNativeAnalysis(r);
            RecentDaysSummary = report.History;
            Summary = $"{date:dd.MM.yyyy} · {r.RawRows - r.DemoRows:N0} echte Messungen · {r.Minutes.Count} abgeschlossene Minuten · {r.Minutes.Count(m => m.Minute.Eligible)} gültige Minuten";
            var coverage = MeasurementCoverage.From(r);
            if (coverage.ObservedMinutes == 0)
            {
                DataQualitySummary = r.DemoRows > 0 && r.RawRows == r.DemoRows
                    ? "Bisher nur Demodaten. Es gibt noch keine echte Messminute für diesen Tag."
                    : r.RawRows > r.DemoRows
                        ? "Erste echte Messpunkte liegen vor, aber noch keine abgeschlossene Messminute."
                        : "Für diesen Tag liegen noch keine echten Messpunkte vor.";
                DataQualityDetails = "Sobald echte, vollständige Minuten vorliegen, zeigt die App hier Lücken und Aufwärmzeit.";
            }
            else
            {
                DataQualitySummary = $"Erste Messminute {Clock(coverage.FirstMinute!.Value)} Uhr · letzte {Clock(coverage.LastMinute!.Value)} Uhr · " +
                    $"{coverage.EligibleMinutes:N0} auswertbar · {coverage.Gaps.Count:N0} Lücke{(coverage.Gaps.Count == 1 ? "" : "n")}.";
                var longest = coverage.LongestGap;
                var gapText = longest is null
                    ? "Zwischen erster und letzter Messminute fehlt keine Minute."
                    : $"Insgesamt fehlen {coverage.MissingMinutes:N0} Minuten; längste Lücke {Clock(longest.Start)}–{Clock(longest.End)} Uhr ({longest.MissingMinutes} Min.).";
                var lastValid = coverage.LastEligibleMinute is { } valid
                    ? $"Letzte auswertbare Minute: {Clock(valid)} Uhr."
                    : "Noch keine auswertbare Minute.";
                DataQualityDetails = $"{gapText} {coverage.WarmupMinutes:N0} Aufwärmminuten und {coverage.IncompleteMinutes:N0} unvollständige Minuten gehen nicht in den Vergleich ein. {lastValid}";
            }
            if (r.SuspectRows > 0)
            {
                DataQualitySummary += $" {r.SuspectRows:N0} verdächtige Einzelwerte bereinigt.";
                DataQualityDetails += " Einzelne offenbar verkürzte Zahlen wurden anhand stabiler Nachbarwerte erkannt und nur für die Auswertung ausgelassen. Die Originaldateien bleiben unverändert.";
            }
            ModelStatus = r.ModelStatus;
            var paired = r.Minutes.Where(m => m.Rule.HasValue && m.Ml.HasValue).ToArray();
            if (r.Forest is null)
                AiSimpleStatus = coverage.EligibleMinutes == 0
                    ? date == DateOnly.FromDateTime(Today)
                        ? "Die KI wartet auf auswertbare Messungen. Verbinde das Gerät und lass die Aufzeichnung laufen."
                        : "Für diesen Tag gibt es keine auswertbaren Messungen. Neue Messungen erscheinen am Tag ihrer Aufzeichnung."
                    : "Die KI lernt deinen Raum gerade kennen. Sie sammelt zuerst einige Stunden zum Üben, bevor sie neue Messungen beurteilt.";
            else if (r.ModelVersion == ResearchAnalysis.LegacyVersion)
                AiSimpleStatus = $"Die KI ist für den {date:dd.MM.yyyy} bereit. Dieses gespeicherte Tagesmodell prüft Änderungen über eine Minute. Neue Tagesmodelle nutzen eine, fünf und 15 Minuten.";
            else if (r.ModelVersion == ResearchAnalysis.PreviousVersion)
                AiSimpleStatus = $"Die KI ist für den {date:dd.MM.yyyy} bereit. Dieses gespeicherte Tagesmodell prüft Änderungen über eine und fünf Minuten. Neue Tagesmodelle nutzen zusätzlich 15 Minuten.";
            else if (r.ModelVersion == ResearchAnalysis.Version)
                AiSimpleStatus = "Die KI hat den bisherigen Alltag an deinem Messplatz gelernt. Sie prüft, ob die Luftwerte oder ihr Verlauf davon abweichen.";
            else
                AiSimpleStatus = $"Dieses gespeicherte Tagesmodell prüft Änderungen über eine, fünf und 15 Minuten.";
            var aiHits = paired.Count(m => m.Ml == true);
            AiComparison = r.PairedCount == 0 ? "Sobald spätere gültige Messungen vorliegen, beginnt der Vergleich mit der festen Regel."
                : "Zum Vergleich prüft eine feste Regel dieselben Minuten. Sie meldet grosse Sprünge; die KI kann auch ungewohnte Kombinationen und langsamere Veränderungen bemerken.";
            AiEvidence = r.Forest is null ? "Die KI sammelt eine getrennte Lern- und Prüfgrundlage aus echten Messungen dieser Messreihe."
                : $"Aus {r.TrainingMinutes:N0} früheren Minuten gelernt, mit {r.CalibrationMinutes:N0} weiteren Mustern getrennt eingestellt. {r.DailyModel?.RoomModel?.ReferenceCount ?? 0} Raumzustände dienen als Vergleich. Die Szenarien deuten das Messmuster; Tätigkeiten wurden nicht als bestätigte Klassen gelernt.";
            var aiEpisodes = ResearchAnalysis.AlertEpisodes(r.Minutes, mlOnly: true);
            RecentAlerts.Clear();
            foreach (var episode in aiEpisodes.TakeLast(3).Reverse())
            {
                var interpretation = EpisodeInterpreter.Explain(r.Minutes, episode);
                RecentAlerts.Add(new($"{Clock(episode[0].Minute.Time)}–{Clock(episode[^1].Minute.Time.AddMinutes(1))} Uhr · {episode.Count} auffällige Minute{(episode.Count == 1 ? "" : "n")}",
                    interpretation.Evidence, interpretation.Scenario,
                    episode.Any(m => m.Rule == true) ? "Auch die feste Regel meldete eine Auffälligkeit." : "Die feste Regel meldete in diesem Zeitraum nichts.",
                    interpretation.LearningHint, interpretation.Alternative, interpretation.Support));
            }
            var dayLabel = date == DateOnly.FromDateTime(Today) ? "Heute" : $"Am {date:dd.MM.yyyy}";
            AiRecentStatus = r.Forest is null ? "Das Tagesmodell lernt noch. KI-Hinweise sind für diesen Tag noch nicht verfügbar."
                : r.PairedCount == 0 ? "Für diesen Tag gibt es noch keine Minuten, die beide Methoden vergleichen können."
                : aiHits == 0 ? $"{dayLabel} passen die geprüften Minuten zum gelernten Alltag. Möglich sind ähnliche Nutzung und Lüftung wie in der Lernphase."
                : $"{dayLabel}: {aiEpisodes.Count:N0} auffällige{(aiEpisodes.Count == 1 ? "r Zeitraum" : " Zeiträume")}. Hier siehst du {(RecentAlerts.Count == 1 ? "den letzten" : "die letzten " + RecentAlerts.Count)}:";
            Comparison = $"Gemeinsam geprüfte Minuten: {r.PairedCount:N0}\nBeide melden: {paired.Count(m => m.Rule == true && m.Ml == true):N0} · nur KI: {paired.Count(m => m.Rule == false && m.Ml == true):N0} · nur Regel: {paired.Count(m => m.Rule == true && m.Ml == false):N0}\nBeide unauffällig: {paired.Count(m => m.Rule == false && m.Ml == false):N0}\n" +
                "Mehr Hinweise bedeuten nicht automatisch bessere Erkennung. Eine Trefferquote braucht unabhängig bekannte Ereignisse.";
            Status = $"Tagesauswertung geladen · {DateTime.Now:HH:mm} Uhr. Aktualisiert sich alle 5 Minuten.";
            OnPropertyChanged(nameof(ReportDirectory));
            await RefreshLocalAnalysisAsync(sourceStamp);
        }
        catch (Exception ex)
        {
            if (!_disposed && !(requestedDate is { } date && SelectionChanged(date, requestedSeriesId, requestedSelectionVersion, requestedDataDirectory)))
                Status = "Aktualisierung fehlgeschlagen: " + ex.Message +
                    (DayAnalysis is null ? "" : " Die angezeigte Auswertung ist weiterhin der Stand von " + AnalysisStand + ".");
        }
        finally
        {
            _gate.Release();
            IsBusy = false;
            if (_rerunRequested && !_disposed) _ = GenerateAsync(false);
        }
    }
    private bool SelectionChanged(DateOnly date, string? seriesId, int version, string? dataDirectory) =>
        version != _selectionVersion || SelectedDate is not { } selectedDate ||
        DateOnly.FromDateTime(selectedDate) != date || SelectedSeries?.Id != seriesId ||
        !string.Equals(_dataDirectory(), dataDirectory, StringComparison.OrdinalIgnoreCase);

    private void ResetNativeAnalysis()
    {
        SelectedDayEvent = null;
        DayAnalysis = null;
        RecentDaysSummary = "";
        AnalysisMinutes = [];
        DayMetrics = [];
        MinuteRows = [];
        AnalysisStand = "Noch keine Tagesauswertung für diese Auswahl geladen.";
        NotifyNativeAnalysis();
    }

    private void UpdateNativeAnalysis(ResearchResult result)
    {
        var previousSelection = SelectedDayEvent;
        var hadAnalysis = DayAnalysis is not null;
        DayAnalysis = DayAnalysisPresentation.From(result);
        AnalysisMinutes = result.Minutes.OrderBy(m => m.Minute.Time).ToArray();
        string[] colours = ["#6EDBC5", "#75AEF5", "#B8A0EF", "#E9AE6A", "#F39C8B", "#6ED8DF"];
        string[] icons = ["co2", "particles", "particles", "voc", "thermometer", "humidity"];
        DayMetrics = DayAnalysis.Metrics.Select(m => new ProjectDayMetric(m, colours[m.FeatureIndex], icons[m.FeatureIndex])).ToArray();
        var culture = CultureInfo.GetCultureInfo("de-CH");
        string Value(MinuteSample m, int index) => index < m.Values.Length && m.Values[index] is { } value && double.IsFinite(value)
            ? value.ToString(index is 0 or 3 ? "0" : "0.0", culture) : "—";
        MinuteRows = AnalysisMinutes.Select(m => new ProjectMinuteRow(Clock(m.Minute.Time) + " Uhr",
            Value(m.Minute, 0), Value(m.Minute, 1), Value(m.Minute, 2), Value(m.Minute, 3), Value(m.Minute, 4), Value(m.Minute, 5),
            m.Minute.Eligible ? "Auswertbar" : m.Minute.Exclusion,
            m.Rule.HasValue ? m.Rule.Value ? "Auffällig" : "Unauffällig" : "Nicht bewertet",
            m.Ml.HasValue ? m.Ml.Value ? "Auffällig" : "Unauffällig" : "Nicht bewertet")).ToArray();
        AnalysisStand = TimeZoneInfo.ConvertTime(result.GeneratedAt, SwissTimeZone).ToString("dd.MM.yyyy · HH:mm") + " Uhr";
        SelectedDayEvent = previousSelection is null ? hadAnalysis ? null : DayAnalysis.Events.FirstOrDefault()
            : DayAnalysis.Events.FirstOrDefault(e => e.Start == previousSelection.Start);
        NotifyNativeAnalysis();
    }

    private void NotifyNativeAnalysis()
    {
        OnPropertyChanged(nameof(DayEventSummary));
        OnPropertyChanged(nameof(HasDayEvents));
        OnPropertyChanged(nameof(HasDayObservations));
    }

    // Wiring is separate so the numeric Tagesauswertung also works without an installed language model.
    public void EnableLocalAnalysis(LocalDayAnalysisService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (_disposed) return;
        var sourceStamp = _nativeSourceStamp;
        _localDayService = service;
        ResetLocalAnalysis();
        OnPropertyChanged(nameof(LocalAnalysisModel));
        _ = RefreshLocalAnalysisAsync(sourceStamp);
    }

    private static string LocalSourceStamp(string directory)
    {
        try
        {
            var files = Directory.EnumerateFiles(directory, "airq*.csv").Order(StringComparer.OrdinalIgnoreCase)
                .Select(path => new FileInfo(path))
                .Select(file => $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", files))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "unavailable"; }
    }

    private bool IsCurrentLocalSnapshot(LocalAnalysisSnapshot snapshot) => !_disposed &&
        ReferenceEquals(_localSnapshot, snapshot) &&
        !SelectionChanged(snapshot.Day, snapshot.SeriesId, snapshot.SelectionVersion, snapshot.DataDirectory);

    private bool IsCurrentLocalRequest(LocalAnalysisSnapshot snapshot, int generation) =>
        !_disposed && generation == _localGeneration && ReferenceEquals(_localAnalysisSnapshot, snapshot) &&
        !SelectionChanged(snapshot.Day, snapshot.SeriesId, snapshot.SelectionVersion, snapshot.DataDirectory);

    private void RefreshLocalCommands()
    {
        OnPropertyChanged(nameof(CanAnalyzeLocally));
        AnalyzeLocallyCommand.RaiseCanExecuteChanged();
        CancelLocalAnalysisCommand.RaiseCanExecuteChanged();
    }

    private void CancelLocalWork()
    {
        _localGeneration++;
        _localCacheCancellation?.Cancel();
        _localCacheCancellation = null;
        _localAnalysisCancellation?.Cancel();
        _localAnalysisCancellation = null;
        _localAnalysisSnapshot = null;
        IsLocalAnalysisBusy = false;
    }

    private void ResetLocalAnalysis()
    {
        CancelLocalWork();
        _localSnapshot = null;
        _localInterpretation = null;
        _localInterpretationSnapshot = null;
        _nativeSourceStamp = "";
        LocalAnalysisText = "Lass dir den gemessenen Tagesverlauf erklären – mit möglichen Abläufen und anderen Erklärungen.";
        LocalAnalysisSource = "Die Grundlage erscheint, sobald die Tagesauswertung geladen ist.";
        LocalAnalysisStand = "Noch keine lokale Tagesdeutung für diese Auswahl erstellt.";
        LocalAnalysisStatus = _localDayService is null ? "Kein lokales Modell eingerichtet."
            : SelectedDate is null || SelectedDate > Today ? "Bitte heute oder einen vergangenen Tag wählen."
            : "Die Messgrundlage für diese Auswahl wird geladen. Das Modell startet erst mit „Lokal auswerten“.";
        OnPropertyChanged(nameof(LocalAnalysisButtonText));
        OnPropertyChanged(nameof(LocalAnalysisModel));
        RefreshLocalCommands();
    }

    private async Task RefreshLocalAnalysisAsync(string sourceStamp)
    {
        _nativeSourceStamp = sourceStamp;
        var service = _localDayService;
        if (_disposed || service is null) return;
        var version = _selectionVersion;
        var directory = _dataDirectory();
        var cancellation = new CancellationTokenSource();
        _localCacheCancellation?.Cancel();
        _localCacheCancellation = cancellation;
        try
        {
            var availability = await service.CheckAvailabilityAsync(cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || version != _selectionVersion ||
                !ReferenceEquals(service, _localDayService) || !string.Equals(directory, _dataDirectory(), StringComparison.OrdinalIgnoreCase)) return;
            var wasAvailable = _localAvailable;
            _localAvailable = availability.IsAvailable;
            if (SelectedDate is not { } day || day > Today || SelectedSeries is not { } series || DayAnalysis is null)
            {
                LocalAnalysisStatus = availability.IsAvailable
                    ? "Die Messgrundlage wird geladen. Das Modell startet erst mit „Lokal auswerten“."
                    : availability.Message;
                RefreshLocalCommands();
                return;
            }
            var date = DateOnly.FromDateTime(day);
            var context = AirQualityContextBuilder.Build(AnalysisMinutes, series.Id, series.Name, date,
                DataQualitySummary + " " + DataQualityDetails,
                "Was war an diesem Tag anhand der Messwerte wahrscheinlich los? Erkläre den Tagesverlauf und die wichtigsten Zeiträume.",
                sourceId: directory);
            var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                context.ContextKey + "\n" + context.SystemPrompt + "\n" + context.SourceText + "\n" + context.DataPrompt)));
            _nativeSourceStamp = sourceStamp;
            if (_localSnapshot is { } same && same.Identity == identity && same.SourceStamp == sourceStamp)
            {
                if (!availability.IsAvailable) LocalAnalysisStatus = availability.Message;
                else if (!wasAvailable && context.HasData)
                    LocalAnalysisStatus = _localInterpretation is null
                        ? "Bereit. „Lokal auswerten“ erklärt diese Messwerte auf diesem Laptop. Beim ersten Mal wird das Modell geladen."
                        : _localInterpretationSnapshot?.Identity == identity
                            ? "Die lokale KI ist wieder bereit. Die gespeicherte Tagesdeutung bleibt sichtbar."
                            : "Die lokale KI ist wieder bereit. Neue Messdaten liegen vor; mit „Aktualisieren“ neu deuten.";
                RefreshLocalCommands();
                return;
            }
            var snapshot = new LocalAnalysisSnapshot(context, identity, sourceStamp, directory, date, series.Id, version);
            _localSnapshot = snapshot;
            // Recording can advance during a long CPU run. Keep that explicit request's immutable
            // evidence snapshot; the next button press will use the refreshed numeric snapshot.
            if (IsLocalAnalysisBusy && _localAnalysisSnapshot is not null)
            {
                LocalAnalysisStatus = "Weitere Messdaten liegen vor. Die laufende Tagesdeutung wird mit ihrem ursprünglichen Messstand fertiggestellt.";
                RefreshLocalCommands();
                return;
            }
            if (_localInterpretation is null)
            {
                LocalAnalysisSource = context.SourceText;
                LocalAnalysisText = "Lass dir den gemessenen Tagesverlauf erklären – mit möglichen Abläufen und anderen Erklärungen.";
                LocalAnalysisStand = "Noch keine lokale Tagesdeutung für diese Auswahl erstellt.";
            }
            else RestoreCompletedLocalInterpretation("");
            if (!context.HasData)
            {
                LocalAnalysisStatus = "Für diese Auswahl fehlen gültige, abgeschlossene Messminuten. Die lokale KI wartet auf auswertbare Messungen.";
                RefreshLocalCommands();
                return;
            }
            LocalAnalysisStatus = _localInterpretation is null ? "Gespeicherte Tagesdeutung wird geprüft …"
                : "Neue Messdaten liegen vor. Die angezeigte Tagesdeutung behält ihren unten angegebenen Stand; mit „Aktualisieren“ neu deuten.";
            var cached = await service.TryReadCachedAsync(context, Path.Combine(directory, "Praxisprojekt", "ki-auswertungen"), cancellation.Token);
            if (!IsCurrentLocalSnapshot(snapshot) || cancellation.IsCancellationRequested) return;
            if (cached is not null) ApplyLocalInterpretation(cached, snapshot);
            else if (_localInterpretation is null) LocalAnalysisStatus = availability.IsAvailable
                ? "Bereit. „Lokal auswerten“ erklärt diese Messwerte auf diesem Laptop. Beim ersten Mal wird das Modell geladen."
                : availability.Message;
            if (!availability.IsAvailable && _localInterpretation is not null)
                LocalAnalysisStatus += " Eine neue Deutung ist derzeit nicht möglich: " + availability.Message;
            if (snapshot.SourceStamp != LocalSourceStamp(snapshot.DataDirectory))
                LocalAnalysisStatus += " Inzwischen sind weitere Messdaten eingetroffen. Die angezeigte Deutung behält ihren angegebenen Stand.";
            RefreshLocalCommands();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_disposed && !cancellation.IsCancellationRequested && version == _selectionVersion)
            {
                _localAvailable = false;
                LocalAnalysisStatus = "Die lokale Tagesdeutung konnte nicht vorbereitet werden: " + ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_localCacheCancellation, cancellation)) _localCacheCancellation = null;
            cancellation.Dispose();
            if (!_disposed) RefreshLocalCommands();
        }
    }

    private void ApplyLocalInterpretation(LocalDayInterpretation interpretation, LocalAnalysisSnapshot snapshot)
    {
        _localInterpretation = interpretation;
        _localInterpretationSnapshot = snapshot;
        LocalAnalysisText = interpretation.Text;
        LocalAnalysisSource = snapshot.Context.SourceText;
        LocalAnalysisStand = "Erstellt am " + TimeZoneInfo.ConvertTime(interpretation.CreatedAt, SwissTimeZone).ToString("dd.MM.yyyy · HH:mm") +
            " Uhr" + (interpretation.FromCache ? " · gespeicherte Tagesdeutung" : " · auf diesem Laptop erstellt");
        LocalAnalysisStatus = interpretation.FromCache ? "Gespeicherte Tagesdeutung für diese Messgrundlage geladen."
            : "Tagesdeutung fertig. Die genannten Abläufe sind mögliche Erklärungen für das Messmuster.";
        OnPropertyChanged(nameof(LocalAnalysisButtonText));
        OnPropertyChanged(nameof(LocalAnalysisModel));
    }

    private void RestoreCompletedLocalInterpretation(string fallback)
    {
        if (_localInterpretation is { } result && _localInterpretationSnapshot is { } snapshot)
            ApplyLocalInterpretation(result, snapshot);
        else
        {
            LocalAnalysisText = fallback;
            LocalAnalysisStand = "Noch keine lokale Tagesdeutung für diese Auswahl erstellt.";
        }
    }

    private async Task AnalyzeLocallyAsync()
    {
        if (!CanAnalyzeLocally || _localDayService is not { } service || _localSnapshot is not { } snapshot) return;
        // If recording has advanced since the numeric snapshot, first load the new measurements.
        if (snapshot.SourceStamp != LocalSourceStamp(snapshot.DataDirectory))
        {
            await GenerateAsync(true);
            if (!CanAnalyzeLocally || _localSnapshot is not { } refreshed) return;
            snapshot = refreshed;
        }
        if (snapshot.SourceStamp == "unavailable")
        {
            LocalAnalysisStatus = "Die Messgrundlage konnte noch nicht vollständig aktualisiert werden. Bitte die Tagesauswertung erneut aktualisieren.";
            return;
        }
        var generation = ++_localGeneration;
        _localCacheCancellation?.Cancel();
        _localCacheCancellation = null;
        var cancellation = new CancellationTokenSource();
        _localAnalysisCancellation = cancellation;
        _localAnalysisSnapshot = snapshot;
        IsLocalAnalysisBusy = true;
        LocalAnalysisStatus = "Die KI deutet diesen Tag auf deinem Laptop. Das Laden des Modells kann einen Moment dauern …";
        LocalAnalysisSource = snapshot.Context.SourceText;
        LocalAnalysisStand = "Neue Tagesdeutung wird erstellt · Messgrundlage: " + snapshot.Context.SourceText;
        var progress = new Progress<string>(text =>
        {
            if (IsCurrentLocalRequest(snapshot, generation) && !cancellation.IsCancellationRequested)
            {
                LocalAnalysisText = text;
                LocalAnalysisStatus = "Die Tagesdeutung entsteht gerade auf diesem Laptop …";
            }
        });
        try
        {
            var result = await service.AnalyzeAsync(snapshot.Context,
                Path.Combine(snapshot.DataDirectory, "Praxisprojekt", "ki-auswertungen"), progress, cancellation.Token);
            if (!IsCurrentLocalRequest(snapshot, generation) || cancellation.IsCancellationRequested) return;
            ApplyLocalInterpretation(result, snapshot);
            if (_localSnapshot?.Identity != snapshot.Identity || snapshot.SourceStamp != LocalSourceStamp(snapshot.DataDirectory))
                LocalAnalysisStatus = "Tagesdeutung fertig. Inzwischen sind weitere Messdaten eingetroffen; die Deutung bezieht sich auf den unten angegebenen Messstand. Mit „Aktualisieren“ neu deuten.";
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentLocalRequest(snapshot, generation))
            {
                RestoreCompletedLocalInterpretation("Die Tagesdeutung wurde abgebrochen. Du kannst sie erneut starten.");
                LocalAnalysisStatus = "Lokale Tagesdeutung abgebrochen.";
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentLocalRequest(snapshot, generation))
            {
                RestoreCompletedLocalInterpretation("Die lokale Tagesdeutung ist noch nicht verfügbar.");
                LocalAnalysisStatus = "Die Tagesdeutung konnte nicht erstellt werden: " + ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_localAnalysisCancellation, cancellation))
            {
                _localAnalysisCancellation = null;
                _localAnalysisSnapshot = null;
                IsLocalAnalysisBusy = false;
            }
            cancellation.Dispose();
        }
    }

    private void CancelLocalAnalysis()
    {
        _localGeneration++;
        _localAnalysisCancellation?.Cancel();
        _localAnalysisCancellation = null;
        _localAnalysisSnapshot = null;
        IsLocalAnalysisBusy = false;
        RestoreCompletedLocalInterpretation("Die Tagesdeutung wurde abgebrochen. Du kannst sie erneut starten.");
        LocalAnalysisStatus = "Lokale Tagesdeutung abgebrochen.";
    }
    private void OpenReport()
    {
        try
        {
            if (IsBusy) return;
            if (_reportPath is null || !File.Exists(_reportPath))
            {
                _reportPath = null;
                OpenReportCommand.RaiseCanExecuteChanged();
                Status = "Kein Bericht verfügbar. Bitte die Tagesauswertung aktualisieren.";
                return;
            }
            Process.Start(new ProcessStartInfo(_reportPath) { UseShellExecute = true });
        }
        catch (Exception ex) { Status = "Bericht konnte nicht geöffnet werden: " + ex.Message; }
    }
    public void Dispose() { _disposed = true; _timer.Stop(); CancelLocalWork(); RefreshCommands(); }
}

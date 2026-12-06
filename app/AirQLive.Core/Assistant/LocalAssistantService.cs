using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AirQLive.Core.Assistant;

/// <summary>
/// Owns one local llama-server process. No server is started by construction or
/// availability checks; the model is loaded only for an actual chat request.
/// </summary>
public sealed class LocalAssistantService : IDisposable
{
    private readonly LocalAssistantOptions _options;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _stateGate = new();
    private readonly Queue<string> _recentLog = new();
    private readonly Timer _idleTimer;
    private readonly string _apiKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private Process? _server;
    private CancellationTokenSource? _activeRequest;
    private DateTimeOffset _lastUseAt = DateTimeOffset.MinValue;
    private bool _disposed;

    public LocalAssistantService(LocalAssistantOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1)
        }) { Timeout = Timeout.InfiniteTimeSpan };
        _idleTimer = new Timer(_ => _ = UnloadWhenIdleAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string ModelName => _options.ModelName;

    public Task<AssistantAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return Task.FromResult(new AssistantAvailability(false, "Der lokale Assistent wurde bereits beendet."));
        if (_options.Port is < 1024 or > 65535 || _options.Threads is < 1 or > 64 ||
            _options.BatchThreads is < 1 or > 64 ||
            _options.ContextSize is < 512 or > 32768 || _options.IdleMinutes is < 1 or > 120)
            return Task.FromResult(new AssistantAvailability(false, "Die Einstellungen des lokalen Assistenten sind ungültig."));
        if (string.IsNullOrWhiteSpace(_options.ModelName))
            return Task.FromResult(new AssistantAvailability(false, "Dem lokalen Modell fehlt ein Name."));
        if (string.IsNullOrWhiteSpace(_options.RuntimePath) || !File.Exists(_options.RuntimePath))
            return Task.FromResult(new AssistantAvailability(false,
                "Die lokale KI-Laufzeit llama-server.exe fehlt. Bitte das vollständige AirQ-Paket einschließlich des KI-Ordners installieren."));
        if (string.IsNullOrWhiteSpace(_options.ModelPath) || !File.Exists(_options.ModelPath))
            return Task.FromResult(new AssistantAvailability(false,
                "Die lokale GGUF-Modelldatei fehlt. Bitte das KI-Modell in den vorgesehenen Modellordner herunterladen."));
        try
        {
            using var file = new FileStream(_options.ModelPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> magic = stackalloc byte[4];
            if (file.Read(magic) != magic.Length || !magic.SequenceEqual("GGUF"u8))
                return Task.FromResult(new AssistantAvailability(false,
                    "Die Modelldatei ist keine gültige GGUF-Datei oder der Download ist noch unvollständig."));
        }
        catch (IOException)
        {
            return Task.FromResult(new AssistantAvailability(false,
                "Die Modelldatei kann gerade nicht gelesen werden. Bitte den Download und freien Speicherplatz prüfen."));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(new AssistantAvailability(false,
                "Auf die lokale Modelldatei kann nicht zugegriffen werden. Bitte die Dateiberechtigungen prüfen."));
        }
        var loaded = false;
        try { loaded = Volatile.Read(ref _server) is { HasExited: false }; }
        catch (InvalidOperationException) { }
        return Task.FromResult(new AssistantAvailability(true,
            loaded ? "Lokales KI-Modell ist geladen." : "Lokales KI-Modell ist bereit und wird bei der ersten Frage geladen."));
    }

    /// <summary>Reports the complete visible answer so far, not individual token fragments.</summary>
    public async Task<string> GenerateAsync(string systemPrompt, IReadOnlyList<AssistantMessage> messages,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(systemPrompt)) throw new ArgumentException("Ein Systemhinweis fehlt.", nameof(systemPrompt));
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) throw new ArgumentException("Bitte zuerst eine Frage eingeben.", nameof(messages));

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_stateGate)
        {
            if (_disposed) { _operationGate.Release(); throw new ObjectDisposedException(nameof(LocalAssistantService)); }
            _activeRequest = requestCancellation;
            _lastUseAt = DateTimeOffset.UtcNow;
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        try
        {
            var available = await CheckAvailabilityAsync(requestCancellation.Token).ConfigureAwait(false);
            if (!available.IsAvailable) throw new InvalidOperationException(available.Message);
            await EnsureServerAsync(requestCancellation.Token).ConfigureAwait(false);
            return await RequestCompletionAsync(systemPrompt, messages, progress, requestCancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_stateGate)
            {
                if (ReferenceEquals(_activeRequest, requestCancellation)) _activeRequest = null;
                _lastUseAt = DateTimeOffset.UtcNow;
                if (!_disposed && _server is { HasExited: false })
                    _idleTimer.Change(TimeSpan.FromMinutes(_options.IdleMinutes), Timeout.InfiniteTimeSpan);
            }
            _operationGate.Release();
        }
    }

    public async Task StopAsync()
    {
        lock (_stateGate)
        {
            _activeRequest?.Cancel();
            if (!_disposed) _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try { await StopOwnedServerAsync().ConfigureAwait(false); }
        finally { _operationGate.Release(); }
    }

    private async Task EnsureServerAsync(CancellationToken cancellationToken)
    {
        if (_server is { HasExited: false }) return;
        _server?.Dispose();
        _server = null;

        // Never attach to an unrelated process on the configured port.
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, _options.Port);
            probe.Server.ExclusiveAddressUse = true;
            probe.Start();
            probe.Stop();
        }
        catch (SocketException)
        {
            throw new InvalidOperationException($"Der lokale KI-Port {_options.Port} ist bereits belegt. Bitte die andere Anwendung schließen oder AirQ neu starten.");
        }

        var process = new Process { StartInfo = BuildStartInfo(_options, _apiKey) };
        process.OutputDataReceived += (_, e) => RecordLog(e.Data);
        process.ErrorDataReceived += (_, e) => RecordLog(e.Data);
        try
        {
            if (!process.Start()) throw new InvalidOperationException("Die lokale KI-Laufzeit konnte nicht gestartet werden.");
            _server = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await WaitForReadyAsync(process, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await StopOwnedServerAsync().ConfigureAwait(false);
            process.Dispose();
            if (ex is Win32Exception)
                throw new InvalidOperationException("llama-server.exe konnte nicht gestartet werden. Bitte prüfen, ob die vollständige Laufzeit samt DLL-Dateien vorhanden ist.", ex);
            throw;
        }
    }

    internal static ProcessStartInfo BuildStartInfo(LocalAssistantOptions options, string apiKey)
    {
        var start = new ProcessStartInfo(options.RuntimePath)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(options.RuntimePath))!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        void Arg(string value) => start.ArgumentList.Add(value);
        Arg("--model"); Arg(Path.GetFullPath(options.ModelPath));
        Arg("--alias"); Arg(options.ModelName);
        Arg("--host"); Arg("127.0.0.1");
        Arg("--port"); Arg(options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Arg("--threads"); Arg(options.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Arg("--threads-batch"); Arg(options.BatchThreads.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Arg("--ctx-size"); Arg(options.ContextSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Arg("--api-key"); Arg(apiKey);
        Arg("--cors-origins"); Arg("localhost");
        Arg("--no-webui");
        Arg("--jinja");
        Arg("--cache-prompt");
        // One request is serialized by the operation gate; extra server slots
        // would consume context memory without useful parallel work.
        Arg("--parallel"); Arg("1");
        // Qwen3.5 needs a template/runtime switch; /no_think is unsupported.
        Arg("--reasoning"); Arg("off");
        return start;
    }

    private async Task WaitForReadyAsync(Process process, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddMinutes(5);
        var url = new Uri($"http://127.0.0.1:{_options.Port}/health");
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException("Das lokale KI-Modell konnte nicht geladen werden. " + RecentLog());
            try
            {
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                probe.CancelAfter(TimeSpan.FromSeconds(3));
                using var response = await _http.GetAsync(url, probe.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.OK && !process.HasExited &&
                    await OwnedModelIsReadyAsync(probe.Token).ConfigureAwait(false)) return;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            catch (HttpRequestException) { }
            catch (JsonException) { }
            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
        }
        throw new InvalidOperationException("Das lokale KI-Modell brauchte länger als fünf Minuten zum Starten. Bitte Speicherplatz und Arbeitsspeicher prüfen. " + RecentLog());
    }

    private async Task<bool> OwnedModelIsReadyAsync(CancellationToken cancellationToken)
    {
        // /health is deliberately unauthenticated in llama.cpp. The private key
        // and model alias make sure a different loopback service is not reused.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_options.Port}/v1/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return false;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var models) || models.ValueKind != JsonValueKind.Array)
            return false;
        return models.EnumerateArray().Any(model => model.ValueKind == JsonValueKind.Object &&
            model.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String &&
            id.GetString() == _options.ModelName);
    }

    private async Task<string> RequestCompletionAsync(string systemPrompt, IReadOnlyList<AssistantMessage> messages,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_options.Port}/v1/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Content = new StringContent(JsonSerializer.Serialize(AssistantProtocol.Request(_options.ModelName, systemPrompt, messages)),
            Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException($"Der lokale Modellserver hat die Anfrage abgelehnt ({(int)response.StatusCode}): {detail[..Math.Min(detail.Length, 600)]}");
            }
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var raw = new StringBuilder();
            var previousVisible = "";
            var complete = false;
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var item = AssistantProtocol.DecodeData(line[5..].Trim());
                if (item.Kind == AssistantStreamKind.Error)
                    throw new InvalidOperationException("Das lokale Modell meldet: " + item.Text);
                if (item.Kind == AssistantStreamKind.Done) { complete = true; break; }
                if (item.Kind != AssistantStreamKind.Content || item.Text.Length == 0) continue;
                raw.Append(item.Text);
                var visible = AssistantProtocol.VisibleText(raw.ToString());
                if (visible == previousVisible) continue;
                previousVisible = visible;
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(visible);
            }
            if (!complete) throw new InvalidOperationException("Die Verbindung zum lokalen Modell wurde vor Ende der Antwort unterbrochen.");
            var answer = AssistantProtocol.VisibleText(raw.ToString()).Trim();
            if (answer.Length == 0) throw new InvalidOperationException("Das lokale Modell hat keine lesbare Antwort geliefert. Bitte die Frage erneut stellen.");
            return answer;
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Die Verbindung zum lokalen KI-Modell ist abgebrochen. Bitte die Frage erneut stellen. " + RecentLog(), ex);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("Die Antwort des lokalen KI-Modells konnte nicht gelesen werden. " + RecentLog(), ex);
        }
    }

    private void RecordLog(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (_stateGate)
        {
            var safe = line.Replace(_apiKey, "[geschützt]", StringComparison.Ordinal);
            _recentLog.Enqueue(safe.Length <= 300 ? safe : safe[..300]);
            while (_recentLog.Count > 60) _recentLog.Dequeue();
        }
    }

    private string RecentLog()
    {
        lock (_stateGate) return string.Join(" | ", _recentLog.TakeLast(3));
    }

    private async Task StopOwnedServerAsync()
    {
        var process = _server;
        _server = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
        }
        catch (InvalidOperationException) { }
        finally { process.Dispose(); }
    }

    private async Task UnloadWhenIdleAsync()
    {
        try
        {
            await _operationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                lock (_stateGate)
                    if (_disposed || _activeRequest is not null || DateTimeOffset.UtcNow - _lastUseAt < TimeSpan.FromMinutes(_options.IdleMinutes))
                        return;
                await StopOwnedServerAsync().ConfigureAwait(false);
            }
            finally { _operationGate.Release(); }
        }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        lock (_stateGate)
        {
            if (_disposed) return;
            _disposed = true;
            _activeRequest?.Cancel();
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        _idleTimer.Dispose();
        StopAsync().GetAwaiter().GetResult();
        _http.Dispose();
        _operationGate.Dispose();
    }
}

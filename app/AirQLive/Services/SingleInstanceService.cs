using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace AirQLive.Services;

/// <summary>Claims ownership before the serial port, settings or CSV writer are created.</summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _listener;
    private bool _disposed;

    // An explicit identity lets verification use an isolated mutex/pipe without touching the running app.
    public SingleInstanceService(string identity = "AirQLive")
    {
        using var windowsIdentity = WindowsIdentity.GetCurrent();
        var user = windowsIdentity.User?.Value ?? Environment.UserName;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity + ":" + user)))[..32];
        _pipeName = "AirQLive-" + key;
        // Global prevents this user from opening the same log in a second Windows session as well.
        _mutex = new Mutex(false, @"Global\AirQLive-" + key);
        try { IsPrimary = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; }
    }

    public bool IsPrimary { get; }

    public void StartListening(Action activate)
    {
        if (!IsPrimary || _listener is not null) return;
        _listener = ListenAsync(activate);
    }

    public async Task<bool> ActivateExistingAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 256, true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 256, true) { AutoFlush = true };
            var process = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if (!uint.TryParse(process, NumberStyles.None, CultureInfo.InvariantCulture, out var processId)) return false;
            // Windows grants the user's foreground permission to the already-running process.
            AllowSetForegroundWindow(processId);
            await writer.WriteLineAsync("ACTIVATE".AsMemory(), timeout.Token).ConfigureAwait(false);
            return await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false) == "OK";
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            AppErrorLog.Write(exception, "Vorhandenes Fenster aktivieren");
            return false;
        }
    }

    private async Task ListenAsync(Action activate)
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_shutdown.Token).ConfigureAwait(false);
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 256, true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 256, true) { AutoFlush = true };
                await writer.WriteLineAsync(Environment.ProcessId.ToString(CultureInfo.InvariantCulture).AsMemory(), requestTimeout.Token).ConfigureAwait(false);
                if (await reader.ReadLineAsync(requestTimeout.Token).ConfigureAwait(false) == "ACTIVATE")
                {
                    activate();
                    await writer.WriteLineAsync("OK".AsMemory(), requestTimeout.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { /* A stalled second launch must not stop future activation. */ }
            catch (Exception exception)
            {
                AppErrorLog.Write(exception, "Einzelinstanz-Aktivierung");
                try { await Task.Delay(1000, _shutdown.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _shutdown.Cancel();
        // The mutex must be released on its owning (application dispatcher) thread.
        if (IsPrimary) _mutex.ReleaseMutex();
        _mutex.Dispose();
        // The asynchronous listener may still be finishing a cancelled operation.
        if (_listener is null) _shutdown.Dispose();
        else _ = _listener.ContinueWith(_ => _shutdown.Dispose(), TaskScheduler.Default);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}

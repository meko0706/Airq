using System.IO.Ports;
using System.IO;
using Microsoft.Win32;

namespace AirQLive.Services;

public sealed class SerialService : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SerialPort? _port;
    private CancellationTokenSource? _readCancellation;
    private Task? _readTask;
    private Task? _pendingOpen;

    public event EventHandler<string>? LineReceived;
    public event EventHandler<Exception?>? ConnectionClosed;

    public bool IsConnected => _port?.IsOpen == true;
    public string? PortName => _port?.PortName;
    public int BaudRate => _port?.BaudRate ?? 0;

    public static IReadOnlyList<string> GetAvailablePorts()
    {
        // Bluetooth COM numbers differ between computers and can block Open().
        var bluetoothPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var devices = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (devices is not null)
                foreach (var name in devices.GetValueNames())
                    if (name.Contains("BthModem", StringComparison.OrdinalIgnoreCase) && devices.GetValue(name) is string port)
                        bluetoothPorts.Add(port);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // COM discovery must still work when the registry cannot be inspected.
        }
        return SerialPort.GetPortNames()
        .Where(name => !bluetoothPorts.Contains(name))
        .OrderBy(name => int.TryParse(name.AsSpan(3), out var number) ? number : int.MaxValue)
        .ThenBy(name => name)
        .ToArray();
    }

    public async Task ConnectAsync(string portName, int baudRate, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pendingOpen is { IsCompleted: false })
                throw new IOException("Der vorherige Verbindungsversuch wird vom Gerätetreiber noch beendet. USB-Verbindung prüfen.");
            await Task.Run(DisconnectCoreAsync).ConfigureAwait(false);
            var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None,
                DtrEnable = false,
                RtsEnable = false,
                NewLine = "\n",
                ReadTimeout = 1000,
                WriteTimeout = 1000,
                Encoding = System.Text.Encoding.UTF8
            };
            var openTask = Task.Run(port.Open, CancellationToken.None);
            _pendingOpen = openTask;
            try
            {
                await openTask.WaitAsync(TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Open cannot be cancelled at the driver level. Dispose only after
                // it returns, including late success, and observe late failures.
                _pendingOpen = openTask.ContinueWith(completed =>
                {
                    _ = completed.Exception;
                    try { port.Dispose(); } catch { }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                throw;
            }
            _port = port;
            _readCancellation = new CancellationTokenSource();
            var readToken = _readCancellation.Token;
            _readTask = Task.Run(() => ReadLoopAsync(port, readToken), CancellationToken.None);
        }
        finally { _gate.Release(); }
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { await Task.Run(DisconnectCoreAsync).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task ReadLoopAsync(SerialPort port, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested && port.IsOpen)
            {
                string? line;
                try { line = await Task.Run(port.ReadLine, cancellationToken).ConfigureAwait(false); }
                catch (TimeoutException) { continue; }
                if (!string.IsNullOrWhiteSpace(line)) LineReceived?.Invoke(this, line.TrimEnd('\r', '\n'));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ObjectDisposedException)
        {
            failure = exception;
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                try { port.Close(); } catch { }
                if (ReferenceEquals(_port, port)) _port = null;
                port.Dispose();
                ConnectionClosed?.Invoke(this, failure);
            }
        }
    }

    private async Task DisconnectCoreAsync()
    {
        var cancellation = _readCancellation;
        var task = _readTask;
        _readCancellation = null;
        _readTask = null;
        cancellation?.Cancel();
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
        if (task is not null)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }
        cancellation?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}

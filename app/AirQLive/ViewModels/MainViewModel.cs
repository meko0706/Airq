using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using AirQLive.Core.Models;
using AirQLive.Core.Services;
using AirQLive.Core.Assistant;
using AirQLive.Infrastructure;
using AirQLive.Models;
using AirQLive.Services;

namespace AirQLive.ViewModels;

public sealed class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SerialService _serial = new();
    private readonly AirQualityParser _parser = new();
    private readonly CsvLogger _logger = new();
    private readonly StatisticsService _statistics = new();
    private readonly SettingsService _settingsService = new();
    private readonly LocalAssistantService _assistantService;
    private readonly BoundedBuffer<AirQualityReading> _history;
    private readonly BoundedBuffer<string> _rawHistory = new(200);
    private readonly bool _suppressAutoConnect;
    private readonly Dictionary<Metric, double?> _mergedValues = new();
    private readonly object _mergeGate = new();
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _demoTimer;
    private CancellationTokenSource? _commitCancellation;
    private CancellationTokenSource? _dayHistoryCancellation;
    private readonly List<AirQualityReading> _dayLiveReadings = new();
    private IReadOnlyList<AirQualityReading> _daySavedReadings = Array.Empty<AirQualityReading>();
    private List<AirQualityReading> _dayChartRows = new();
    private IReadOnlyList<AirQualityReading>? _pausedChartRows;
    private DateTimeOffset _dayStart;
    private DateTimeOffset _nextDayStart;
    private DateTimeOffset _chartNow = DateTimeOffset.Now;
    private DateTimeOffset _lastDayHistoryAttempt = DateTimeOffset.MinValue;
    private bool _dayRowsChanged = true;
    private bool _isTodayChart;
    private bool _isLoadingDayHistory;
    private string? _dayHistoryError;
    private DateTimeOffset? _lastDataAt;
    private DateTimeOffset? _lastScd40At;
    private DateTimeOffset? _lastSen55At;
    private DateTimeOffset? _connectedAt;
    private DateTimeOffset _lastReconnectAttempt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastChartAgeRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _demoStarted;
    private long _sequence;
    private long _receivedMessages;
    private long _parserErrors;
    private long _savedReadings;
    private DateTimeOffset? _lastSavedAt;
    private string _settingsStatus = "Änderungen mit EINSTELLUNGEN SPEICHERN dauerhaft übernehmen.";
    private string _diagnosticActionStatus = "";
    private string _selectedPage;
    private string _selectedPort;
    private int _selectedBaudRate;
    private string _connectionStatus = "GETRENNT";
    private string _systemStatus = "BEREIT";
    private string _lastMeasurementText = "Noch keine Messung";
    private string _scd40Status = "KEINE DATEN";
    private string _sen55Status = "KEINE DATEN";
    private string _lastRawMessage = "—";
    private string _rawText = string.Empty;
    private string _lastError = "—";
    private Sen55Diagnostics? _deviceDiagnostics;
    private bool _rawPaused;
    private bool _chartPaused;
    private bool _showAllChartMetrics;
    private bool _manualDisconnect;
    private bool _isConnecting;
    private bool _isRecovering;
    private bool _isDisposing;
    private bool _isCompact;
    private bool _isLogging;
    private int _chartMinutes;
    private MetricOption _selectedMetric;
    private AirQualityReading? _currentReading;

    public MainViewModel()
    {
        Settings = _settingsService.Load();
        Project = new ProjectViewModel(() => LoggingFolder);
        _suppressAutoConnect = Environment.GetCommandLineArgs().Any(argument => argument.Equals("--no-connect", StringComparison.OrdinalIgnoreCase));
        _history = new BoundedBuffer<AirQualityReading>(Settings.MaximumHistory);
        _selectedPort = Settings.SelectedPort;
        _selectedBaudRate = Settings.BaudRate;
        _selectedPage = Settings.StartPage;
        _chartMinutes = Settings.DefaultChartMinutes;
        _isTodayChart = Settings.DefaultChartToday;
        (_dayStart, _nextDayStart) = DailyChartHistory.GetDayBounds(_chartNow);

        Metrics = new ObservableCollection<MetricOption>
        {
            new(Metric.Co2, "CO₂", "ppm", "#6EDBC5"),
            new(Metric.Pm2_5, "PM2.5", "µg/m³", "#75AEF5"),
            new(Metric.Pm10, "PM10", "µg/m³", "#B8A0EF"),
            new(Metric.Voc, "VOC", "Index", "#E9AE6A"),
            new(Metric.Nox, "NOx", "Index", "#EE8EA1"),
            new(Metric.OutdoorTemperature, "Temperatur SEN55", "°C", "#F39C8B"),
            new(Metric.OutdoorHumidity, "Feuchte SEN55", "%", "#6ED8DF"),
            new(Metric.Temperature, "Temperatur intern", "°C", "#D9BA86"),
            new(Metric.Humidity, "Feuchte intern", "%", "#A0CBEE"),
            new(Metric.Pm1, "PM1.0", "µg/m³", "#92B9EB"),
            new(Metric.Pm4, "PM4.0", "µg/m³", "#C7B8EB")
        };
        _selectedMetric = Metrics[0];
        LiveMetricRows = new ObservableCollection<LiveMetricRowViewModel>(Metrics.Select(metric => new LiveMetricRowViewModel(metric, NotifyChartChanged)));

        SensorCardViewModel Card(Metric metric, string? title = null) => new(Metrics.Single(option => option.Metric == metric), title);
        SensorCards = new ObservableCollection<SensorCardViewModel>
        {
            Card(Metric.Co2),
            Card(Metric.Pm2_5),
            Card(Metric.Voc),
            Card(Metric.Nox),
            Card(Metric.OutdoorTemperature, "TEMPERATUR · SEN55"),
            Card(Metric.OutdoorHumidity, "FEUCHTE · SEN55"),
            Card(Metric.Temperature, "TEMPERATUR INTERN · SCD40"),
            Card(Metric.Humidity, "FEUCHTE INTERN · SCD40")
        };
        PmCards = new ObservableCollection<SensorCardViewModel>
        {
            Card(Metric.Pm1),
            Card(Metric.Pm2_5),
            Card(Metric.Pm4),
            Card(Metric.Pm10)
        };
        StatisticsRows = new ObservableCollection<StatisticRowViewModel>(Metrics
            .Where(option => option.Metric is not (Metric.Pm1 or Metric.Pm4))
            .Select(option => new StatisticRowViewModel(
                option.Metric is Metric.Temperature or Metric.Humidity ? option.Name + " (SCD40)" : option.Name,
                option.Unit, option.Metric)));

        ShowDashboardCommand = new RelayCommand(() => SelectedPage = "Dashboard");
        ShowChartsCommand = new RelayCommand(() => SelectedPage = "Charts");
        ShowStatisticsCommand = new RelayCommand(() => SelectedPage = "Statistics");
        ShowProjectCommand = new RelayCommand(() => SelectedPage = "Project");
        ShowDiagnosticsCommand = new RelayCommand(() => SelectedPage = "Diagnostics");
        ShowSettingsCommand = new RelayCommand(() => SelectedPage = "Settings");
        RefreshPortsCommand = new RelayCommand(RefreshPorts);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsConnected && !DemoMode && !_isConnecting);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => IsConnected);
        ToggleLoggingCommand = new AsyncRelayCommand(ToggleLoggingAsync);
        ClearRawCommand = new RelayCommand(ClearRaw);
        ToggleRawPauseCommand = new RelayCommand(() => RawPaused = !RawPaused);
        ToggleChartPauseCommand = new RelayCommand(() => ChartPaused = !ChartPaused);
        ResetChartCommand = new RelayCommand(() => { _history.Clear(); ChartPaused = false; _pausedChartRows = null; NotifyChartChanged(); RefreshStatistics(); });
        ResetSessionCommand = new RelayCommand(() => { _statistics.Reset(); RefreshStatistics(); });
        Range1Command = new RelayCommand(() => ChartMinutes = 1);
        Range5Command = new RelayCommand(() => ChartMinutes = 5);
        Range15Command = new RelayCommand(() => ChartMinutes = 15);
        Range30Command = new RelayCommand(() => ChartMinutes = 30);
        Range60Command = new RelayCommand(() => ChartMinutes = 60);
        RangeTodayCommand = new RelayCommand(ShowTodayChart);
        SaveSettingsCommand = new RelayCommand(SaveSettings);
        OpenLoggingFolderCommand = new RelayCommand(OpenLoggingFolder);
        ChooseLoggingFolderCommand = new RelayCommand(ChooseLoggingFolder, () => !IsLogging);
        OpenErrorLogCommand = new RelayCommand(OpenErrorLog);
        CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);
        ToggleCompactCommand = new RelayCommand(() => IsCompact = !IsCompact);
        ShowAllChartLinesCommand = new RelayCommand(() => SetAllChartLines(true));
        HideAllChartLinesCommand = new RelayCommand(() => SetAllChartLines(false));

        var aiRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirQLive", "KI");
        _assistantService = new LocalAssistantService(LocalAiProfile.CreateOptions(aiRoot));
        Project.EnableLocalAnalysis(new LocalDayAnalysisService(_assistantService));
        Assistant = new AssistantViewModel(_assistantService, BuildAssistantContext, () => SelectedPage = "Project");
        ShowAssistantCommand = new RelayCommand(() =>
        {
            SelectedPage = "Assistant";
            Project.Start();
            Assistant.RefreshContext();
            _ = Assistant.InitializeAsync();
        });
        Project.PropertyChanged += OnProjectContextChanged;

        _serial.LineReceived += OnSerialLineReceived;
        _serial.ConnectionClosed += OnConnectionClosed;
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, StatusTick, System.Windows.Application.Current.Dispatcher);
        _demoTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, DemoTick, System.Windows.Application.Current.Dispatcher);
        RefreshPorts();
    }

    public AppSettings Settings { get; }
    public ProjectViewModel Project { get; }
    public AssistantViewModel Assistant { get; }
    public RelayCommand ShowProjectCommand { get; }
    public RelayCommand ShowAssistantCommand { get; }
    public ObservableCollection<string> Ports { get; } = new();
    public IReadOnlyList<int> BaudRates { get; } = new[] { 9600, 19200, 38400, 57600, 115200, 230400 };
    public ObservableCollection<MetricOption> Metrics { get; }
    public ObservableCollection<LiveMetricRowViewModel> LiveMetricRows { get; }
    public ObservableCollection<SensorCardViewModel> SensorCards { get; }
    public ObservableCollection<SensorCardViewModel> PmCards { get; }
    public ObservableCollection<StatisticRowViewModel> StatisticsRows { get; }

    public RelayCommand ShowDashboardCommand { get; }
    public RelayCommand ShowChartsCommand { get; }
    public RelayCommand ShowStatisticsCommand { get; }
    public RelayCommand ShowDiagnosticsCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }
    public RelayCommand RefreshPortsCommand { get; }
    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand DisconnectCommand { get; }
    public AsyncRelayCommand ToggleLoggingCommand { get; }
    public RelayCommand ClearRawCommand { get; }
    public RelayCommand ToggleRawPauseCommand { get; }
    public RelayCommand ToggleChartPauseCommand { get; }
    public RelayCommand ResetChartCommand { get; }
    public RelayCommand ResetSessionCommand { get; }
    public RelayCommand Range1Command { get; }
    public RelayCommand Range5Command { get; }
    public RelayCommand Range15Command { get; }
    public RelayCommand Range30Command { get; }
    public RelayCommand Range60Command { get; }
    public RelayCommand RangeTodayCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand OpenLoggingFolderCommand { get; }
    public RelayCommand ChooseLoggingFolderCommand { get; }
    public RelayCommand OpenErrorLogCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }
    public RelayCommand ToggleCompactCommand { get; }
    public RelayCommand ShowAllChartLinesCommand { get; }
    public RelayCommand HideAllChartLinesCommand { get; }

    public string SelectedPage { get => _selectedPage; set => SetProperty(ref _selectedPage, value); }
    public string SelectedPort
    {
        get => _selectedPort;
        set
        {
            // Removing a COM port clears ComboBox.SelectedItem temporarily. Keep
            // the user's chosen port so a returning device can reconnect.
            if (string.IsNullOrWhiteSpace(value)) return;
            if (SetProperty(ref _selectedPort, value)) Settings.SelectedPort = value;
        }
    }
    public int SelectedBaudRate
    {
        get => _selectedBaudRate;
        set { if (SetProperty(ref _selectedBaudRate, value)) Settings.BaudRate = value; }
    }
    public string ConnectionStatus { get => _connectionStatus; private set { if (SetProperty(ref _connectionStatus, value)) RaiseConnectionProperties(); } }
    public string SystemStatus { get => _systemStatus; private set => SetProperty(ref _systemStatus, value); }
    public string LoggingStatus => IsLogging ? "AKTIV" : "AUS";
    public bool CanEditConnectionSettings => !IsConnected && !_isConnecting;
    public string SettingsStatus { get => _settingsStatus; private set => SetProperty(ref _settingsStatus, value); }
    public string RecordingFile => _logger.CurrentPath ?? "Noch keine Datei geöffnet.";
    public string RecordingSummary => _lastSavedAt is { } saved
        ? $"{_savedReadings:N0} Messpunkte in dieser Aufzeichnung gespeichert · zuletzt {saved:HH:mm:ss} Uhr."
        : "In dieser Aufzeichnung wurde noch kein Messpunkt gespeichert.";
    public string RecordingHint
    {
        get
        {
            if (DemoMode) return "Demoanzeige – es werden keine echten Sensordaten ausgewertet.";
            if (!IsConnected) return Ports.Count == 0
                ? "Kein USB-Messgerät gefunden. Gerät anschliessen und NEU SUCHEN wählen."
                : !Ports.Contains(SelectedPort)
                    ? "Gespeicherter COM-Port ist nicht verfügbar. Port unter EINSTELLUNGEN auswählen."
                    : "Messgerät getrennt. VERBINDEN wählen, um neue Daten zu erfassen.";
            var now = DateTimeOffset.Now;
            if (CurrentDeviceDiagnostics is { HasError: true })
                return "Das Messgerät meldet einen Sensorfehler. Details unter DIAGNOSE prüfen.";
            var scdFresh = ConnectionHealth.IsFresh(_lastScd40At, now);
            var senFresh = ConnectionHealth.IsFresh(_lastSen55At, now);
            if (!scdFresh && !senFresh) return "USB verbunden, aber noch keine aktuellen Sensordaten empfangen.";
            if (!scdFresh) return "SCD40 liefert gerade keine Daten; CO₂ und Innenklima fehlen.";
            if (!senFresh) return "SEN55 liefert gerade keine Daten; Partikel, VOC und Aussenklima fehlen.";
            if (!IsLogging) return "Beide Sensoren liefern Daten. Zum Speichern oben „Speichern: AUS“ wählen.";
            if (_lastSavedAt is null) return "Speicherung bereit. Warte auf den ersten bestätigten Schreibvorgang.";
            if (now - _lastSavedAt > TimeSpan.FromSeconds(30))
                return "Messdaten kommen an, aber seit über 30 Sekunden wurde kein neuer Messpunkt gespeichert. DIAGNOSE prüfen.";
            if (_connectedAt is { } connected && now - connected < TimeSpan.FromMinutes(15))
                return $"Gespeichert um {_lastSavedAt:HH:mm:ss} Uhr · Aufwärmphase noch {Math.Max(1, (int)Math.Ceiling((TimeSpan.FromMinutes(15) - (now - connected)).TotalMinutes))} Min.";
            return $"Beide Sensoren aktuell · zuletzt gespeichert {_lastSavedAt:HH:mm:ss} Uhr.";
        }
    }
    public string LastMeasurementText { get => _lastMeasurementText; private set => SetProperty(ref _lastMeasurementText, value); }
    public string Scd40Status { get => _scd40Status; private set => SetProperty(ref _scd40Status, value); }
    public string Sen55Status { get => _sen55Status; private set => SetProperty(ref _sen55Status, value); }
    public string LastRawMessage { get => _lastRawMessage; private set => SetProperty(ref _lastRawMessage, value); }
    public string RawText { get => _rawText; private set => SetProperty(ref _rawText, value); }
    public string LastError { get => _lastError; private set => SetProperty(ref _lastError, value); }
    private Sen55Diagnostics? CurrentDeviceDiagnostics => !DemoMode && IsConnected && _deviceDiagnostics is { } d && d.IsFresh(DateTimeOffset.Now) ? d : null;
    public string GasDiagnosticStatus => CurrentDeviceDiagnostics?.GasSummary ?? "Nicht geprüft – warte auf aktuelle Geräte-Diagnose";
    public string DeviceDiagnosticStatus => CurrentDeviceDiagnostics?.DeviceSummary ?? "Firmware muss SEN55_DIAG senden. Alte Daten gelten nach 30 Sekunden als veraltet.";
    public string DeviceDiagnosticDetails => CurrentDeviceDiagnostics is { } d
        ? $"Modell: {d.Model} · Register: {(d.Status.HasValue ? $"0x{d.Status.Value:X8}" : "nicht lesbar")} · NOx-Rohsignal: {d.RawNox?.ToString() ?? "nicht verfügbar"} · VOC-Rohsignal: {d.RawVoc?.ToString() ?? "nicht verfügbar"}\n" +
          $"Empfangen: {d.ReceivedAt:HH:mm:ss} · Gerätelaufzeit: {TimeSpan.FromSeconds(d.UptimeSeconds):g} · Firmware: {d.Firmware}" +
          (d.RawError != 0 ? $" · Rohdaten-Lesefehler: {d.RawError}" : "")
        : "Die technische Fehlerdiagnose ersetzt keinen Reaktions- oder Kalibrierungstest.";
    public string ConnectionDuration => _connectedAt is { } started && (IsConnected || DemoMode) ? FormatDuration(DateTimeOffset.Now - started) : "—";
    public string MessageCount => _receivedMessages.ToString("N0");
    public string ParserErrorCount => _parserErrors.ToString("N0");
    public string ActivePort => DemoMode ? "DEMO" : IsConnected ? SelectedPort : "—";
    public string ActiveBaud => DemoMode ? "—" : IsConnected ? SelectedBaudRate.ToString("N0") : "—";
    public bool IsConnected => _serial.IsConnected;
    public bool RawPaused { get => _rawPaused; set { if (SetProperty(ref _rawPaused, value)) OnPropertyChanged(nameof(RawPauseLabel)); } }
    public string RawPauseLabel => RawPaused ? "Fortsetzen" : "Pausieren";
    public bool ChartPaused
    {
        get => _chartPaused;
        set
        {
            if (_chartPaused == value) return;
            _pausedChartRows = value ? GetChartRows().ToArray() : null;
            SetProperty(ref _chartPaused, value);
            OnPropertyChanged(nameof(ChartPauseLabel));
            NotifyChartChanged();
        }
    }
    public string ChartPauseLabel => ChartPaused ? "Fortsetzen" : "Pausieren";
    public bool IsCompact { get => _isCompact; set { if (SetProperty(ref _isCompact, value)) CompactModeChanged?.Invoke(this, value); } }
    public bool IsLogging { get => _isLogging; private set { if (SetProperty(ref _isLogging, value)) { OnPropertyChanged(nameof(LoggingStatus)); OnPropertyChanged(nameof(RecordingHint)); ChooseLoggingFolderCommand.RaiseCanExecuteChanged(); LoggingChanged?.Invoke(this, value); } } }
    public bool DemoMode
    {
        get => Settings.DemoMode;
        set
        {
            if (Settings.DemoMode == value) return;
            Settings.DemoMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RecordingHint));
            _ = ApplyDemoModeAsync();
        }
    }
    public bool AlwaysOnTop
    {
        get => Settings.AlwaysOnTop;
        set { if (Settings.AlwaysOnTop != value) { Settings.AlwaysOnTop = value; OnPropertyChanged(); AlwaysOnTopChanged?.Invoke(this, value); } }
    }
    public bool AutoReconnect { get => Settings.AutoReconnect; set { Settings.AutoReconnect = value; OnPropertyChanged(); } }
    public bool StartWithWindows { get => Settings.StartWithWindows; set { Settings.StartWithWindows = value; OnPropertyChanged(); } }
    public bool StartMinimizedToTray { get => Settings.StartMinimizedToTray; set { Settings.StartMinimizedToTray = value; OnPropertyChanged(); } }
    public bool MinimizeToTray { get => Settings.MinimizeToTray; set { Settings.MinimizeToTray = value; OnPropertyChanged(); } }
    public bool AutoStartLogging { get => Settings.AutoStartLogging; set { Settings.AutoStartLogging = value; OnPropertyChanged(); } }
    public string LoggingFolder
    {
        get => Settings.LoggingFolder;
        set
        {
            if (IsLogging) return;
            try
            {
                if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
                    throw new IOException("Bitte einen vollständigen Ordnerpfad eingeben oder ORDNER AUSWÄHLEN verwenden.");
                var folder = Path.GetFullPath(value.Trim());
                if (string.Equals(folder, Settings.LoggingFolder, StringComparison.OrdinalIgnoreCase)) return;
                Settings.LoggingFolder = folder;
                OnPropertyChanged();
                Project.DataDirectoryChanged();
                ResetDayHistory(DateTimeOffset.Now);
                NotifyChartChanged();
                if (IsTodayChart) _ = LoadDayHistoryAsync();
                SettingsStatus = "Neuer Datenordner gewählt. EINSTELLUNGEN SPEICHERN übernimmt die Auswahl dauerhaft.";
            }
            catch (Exception exception)
            {
                SettingsStatus = exception.Message;
                OnPropertyChanged();
            }
        }
    }
    public string LoggingMode
    {
        get => Settings.LoggingMode;
        set { if (IsLogging || value is not ("Session" or "Täglich")) return; Settings.LoggingMode = value; OnPropertyChanged(); }
    }
    public int MaximumHistory { get => Settings.MaximumHistory; set { Settings.MaximumHistory = Math.Clamp(value, 100, 100000); _history.Capacity = Settings.MaximumHistory; OnPropertyChanged(); } }
    public int UiUpdateRateMs { get => Settings.UiUpdateRateMs; set { Settings.UiUpdateRateMs = Math.Clamp(value, 100, 5000); OnPropertyChanged(); } }
    public int ChartMinutes
    {
        get => _chartMinutes;
        set
        {
            if (value is not (1 or 5 or 15 or 30 or 60)) return;
            ChartPaused = false;
            SetProperty(ref _chartMinutes, value);
            _isTodayChart = false;
            Settings.DefaultChartMinutes = value;
            Settings.DefaultChartToday = false;
            _pausedChartRows = null;
            OnPropertyChanged(nameof(IsTodayChart));
            OnPropertyChanged(nameof(ChartRangeLabel));
            NotifyChartChanged();
        }
    }
    public bool IsTodayChart => _isTodayChart;
    public string ChartRangeLabel => IsTodayChart ? "Heute · ab 00:00 Uhr" : $"Letzte {ChartMinutes} min";
    public DateTimeOffset? ChartRangeStart => IsTodayChart ? _dayStart : null;
    public DateTimeOffset? ChartRangeEnd => IsTodayChart ? (_chartNow > _dayStart ? _chartNow : _dayStart.AddSeconds(1)) : null;
    public string ChartHistoryStatus
    {
        get
        {
            if (_isLoadingDayHistory) return "Gespeicherte Messungen von heute werden geladen …";
            if (_dayHistoryError is { } error) return "Gespeicherter Verlauf konnte nicht vollständig geladen werden: " + error;
            var rows = GetTodayRows();
            if (rows.Count == 0) return "Heute sind noch keine echten Messungen vorhanden. Neue Messwerte erscheinen hier automatisch.";
            var last = TimeZoneInfo.ConvertTime(rows[^1].ReceivedTimestamp, DailyChartHistory.SwissTimeZone);
            return $"{rows.Count:N0} Messpunkte seit 00:00 Uhr · gespeicherte und aktuelle Messungen · letzter Punkt {last:HH:mm} Uhr. Lücken bleiben sichtbar.";
        }
    }
    public MetricOption SelectedMetric { get => _selectedMetric; set { if (SetProperty(ref _selectedMetric, value)) { OnPropertyChanged(nameof(ChartTitle)); OnPropertyChanged(nameof(ChartUnit)); OnPropertyChanged(nameof(ChartAccent)); NotifyChartChanged(); } } }
    public string ChartTitle => ShowAllChartMetrics ? "Alle Messwerte" : SelectedMetric.Name;
    public string ChartUnit => ShowAllChartMetrics ? "relative Skala" : SelectedMetric.Unit;
    public string ChartAccent => SelectedMetric.Accent;
    public bool ShowAllChartMetrics
    {
        get => _showAllChartMetrics;
        set
        {
            if (!SetProperty(ref _showAllChartMetrics, value)) return;
            OnPropertyChanged(nameof(ChartTitle));
            OnPropertyChanged(nameof(ChartUnit));
            OnPropertyChanged(nameof(ChartSeries));
            OnPropertyChanged(nameof(ChartScaleHint));
        }
    }
    public string ChartScaleHint => ShowAllChartMetrics
        ? "Alle Kurven · relative Skala pro Messwert"
        : $"Einzelansicht · {ChartUnit}";
    public IReadOnlyList<ChartSeries> ChartSeries
    {
        get
        {
            var rows = GetChartRows();
            IEnumerable<MetricOption> metrics = ShowAllChartMetrics
                ? LiveMetricRows.Where(row => row.IsVisible).Select(row => row.Option)
                : new[] { SelectedMetric };
            return metrics.Select(metric => new ChartSeries(
                    metric.Name,
                    metric.Unit,
                    metric.Accent,
                    rows.Select(row => (row.ReceivedTimestamp, Value: row.Get(metric.Metric)))
                        .Where(item => item.Value is { } number && double.IsFinite(number))
                        .Select(item => new ChartPoint(item.ReceivedTimestamp, item.Value!.Value))
                        .ToArray()))
                .ToArray();
        }
    }
    public IReadOnlyList<ChartPoint> ChartPoints
    {
        get
        {
            return GetChartRows()
                .Select(row => (row.ReceivedTimestamp, Value: row.Get(SelectedMetric.Metric)))
                .Where(item => item.Value is { } number && double.IsFinite(number))
                .Select(item => new ChartPoint(item.ReceivedTimestamp, item.Value!.Value))
                .ToArray();
        }
    }
    public AirQualityReading? CurrentReading { get => _currentReading; private set => SetProperty(ref _currentReading, value); }
    public string DemoBanner => DemoMode ? "DEMO-MODUS · KEINE ECHTEN SENSORDATEN" : string.Empty;
    public bool HasDemoBanner => DemoMode;

    public event EventHandler<bool>? CompactModeChanged;
    public event EventHandler<bool>? AlwaysOnTopChanged;
    public event EventHandler<bool>? LoggingChanged;

    public async Task StartAsync()
    {
        _statusTimer.Start();
        if (IsTodayChart) _ = LoadDayHistoryAsync();
        AlwaysOnTopChanged?.Invoke(this, AlwaysOnTop);
        if (Settings.StartWithWindows)
        {
            try { AutoStartService.SetEnabled(true); }
            catch (Exception exception) { LastError = "Windows-Autostart konnte nicht aktualisiert werden: " + exception.Message; }
        }
        if (Settings.AutoStartLogging) await StartLoggingAsync();
        Project.Start();
        await Assistant.InitializeAsync();
        if (DemoMode) StartDemo();
        else if (Settings.AutoReconnect && !_suppressAutoConnect && Ports.Count > 0) await ConnectAsync();
    }

    public void RefreshPorts()
    {
        IReadOnlyList<string> ports;
        try { ports = SerialService.GetAvailablePorts(); }
        catch (Exception exception)
        {
            LastError = "COM-Ports konnten nicht gesucht werden: " + exception.Message;
            return;
        }
        foreach (var missing in Ports.Where(port => !ports.Contains(port)).ToArray()) Ports.Remove(missing);
        foreach (var port in ports.Where(port => !Ports.Contains(port))) Ports.Add(port);
        // A sole port is selected only before the user has made a choice.
        // Keep a temporarily unavailable port as the reconnect preference.
        if (string.IsNullOrWhiteSpace(SelectedPort) && Ports.Count == 1) SelectedPort = Ports[0];
        else OnPropertyChanged(nameof(SelectedPort));
        if (!IsConnected && !_isConnecting)
            LastError = Ports.Count == 0 ? "Kein USB-Messgerät gefunden. AirQ per USB-Datenkabel anschließen und NEU SUCHEN wählen."
                : !Ports.Contains(SelectedPort) ? "Bitte den COM-Port des AirQ-Geräts in den Einstellungen auswählen." : "—";
        OnPropertyChanged(nameof(RecordingHint));
    }

    public async Task ConnectAsync()
    {
        if (DemoMode || _isConnecting || _isDisposing) return;
        RefreshPorts();
        if (!Ports.Contains(SelectedPort))
        {
            ConnectionStatus = "FEHLER";
            LastError = Ports.Count == 0 ? "Kein USB-Messgerät gefunden. AirQ per USB-Datenkabel anschließen."
                : "Bitte den COM-Port des AirQ-Geräts in den Einstellungen auswählen.";
            return;
        }
        _manualDisconnect = false;
        _isConnecting = true;
        ClearLiveReadings();
        _deviceDiagnostics = null;
        _lastReconnectAttempt = DateTimeOffset.Now;
        ConnectionStatus = "VERBINDE…";
        LastError = "—";
        try
        {
            await _serial.ConnectAsync(SelectedPort, SelectedBaudRate);
            _connectedAt = DateTimeOffset.Now;
            ConnectionStatus = "VERBUNDEN";
            SystemStatus = "WARMING UP";
        }
        catch (Exception exception)
        {
            ConnectionStatus = "FEHLER";
            LastError = exception.Message;
        }
        finally
        {
            _isConnecting = false;
            RaiseConnectionProperties();
        }
    }

    public async Task DisconnectAsync()
    {
        _manualDisconnect = true;
        await _serial.DisconnectAsync();
        ClearLiveReadings();
        ConnectionStatus = "GETRENNT";
        SystemStatus = "BEREIT";
    }

    public async Task ReconnectAsync()
    {
        if (_isConnecting || _isRecovering || _isDisposing) return;
        _isRecovering = true;
        _manualDisconnect = false;
        try
        {
            if (DemoMode) return;
            await _serial.DisconnectAsync();
            await ConnectAsync();
        }
        finally { _isRecovering = false; }
    }

    public async Task ToggleLoggingAsync()
    {
        if (IsLogging) await StopLoggingAsync(); else await StartLoggingAsync();
    }

    private async Task StartLoggingAsync()
    {
        try
        {
            var mode = LoggingMode.Equals("Session", StringComparison.OrdinalIgnoreCase) ? CsvFileMode.Session : CsvFileMode.Daily;
            await _logger.StartAsync(ValidatedLoggingFolder(), mode);
            _lastSavedAt = null;
            _savedReadings = 0;
            IsLogging = true;
            OnPropertyChanged(nameof(RecordingFile));
            OnPropertyChanged(nameof(RecordingSummary));
        }
        catch (Exception exception)
        {
            LastError = $"Logging: {exception.Message}";
            AppErrorLog.Write(exception, "Aufzeichnung starten");
            IsLogging = _logger.IsActive;
        }
    }

    private async Task StopLoggingAsync()
    {
        try { await _logger.StopAsync(); }
        catch (Exception exception)
        {
            LastError = "Aufzeichnung konnte nicht sauber beendet werden: " + exception.Message;
            AppErrorLog.Write(exception, "Aufzeichnung beenden");
        }
        finally { IsLogging = _logger.IsActive; }
    }

    private void OnSerialLineReceived(object? sender, string line)
    {
        var receivedAt = DateTimeOffset.Now;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => AddRawLine(receivedAt, line));
        if (line.Contains("SEN55_DIAG:", StringComparison.Ordinal))
        {
            var diagnostic = Sen55Diagnostics.Parse(line, receivedAt);
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
            {
                _deviceDiagnostics = diagnostic;
                RaiseDiagnosticProperties();
                if (diagnostic is null) { LastError = "Ungültige SEN55-Diagnosezeile empfangen."; return; }
                try
                {
                    var directory = Path.Combine(LoggingFolder, "Geraetediagnose");
                    Directory.CreateDirectory(directory);
                    File.AppendAllText(Path.Combine(directory, $"sen55_{receivedAt:yyyy-MM-dd}.jsonl"),
                        System.Text.Json.JsonSerializer.Serialize(diagnostic) + Environment.NewLine);
                }
                catch (Exception ex) { LastError = "Gerätediagnose konnte nicht gespeichert werden: " + ex.Message; }
            });
            return;
        }
        var patch = _parser.Parse(line, receivedAt);
        if (patch is null)
        {
            if (line.Contains("SCD40:", StringComparison.OrdinalIgnoreCase) || line.Contains("SEN55:", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _parserErrors);
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(ParserErrorCount)));
            }
            return;
        }

        lock (_mergeGate)
        {
            foreach (var item in patch.Values) _mergedValues[item.Key] = item.Value;
            _lastDataAt = patch.ReceivedTimestamp;
            if (patch.ContainsScd40Data) _lastScd40At = patch.ReceivedTimestamp;
            if (patch.ContainsSen55Data) _lastSen55At = patch.ReceivedTimestamp;
            // Commit at a bounded interval even when lines keep arriving. A
            // debounce here could indefinitely postpone every measurement.
            if (_commitCancellation is not null) return;
            var cancellation = new CancellationTokenSource();
            _commitCancellation = cancellation;
            var token = cancellation.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(Math.Clamp(Settings.UiUpdateRateMs, 100, 5000), token);
                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        lock (_mergeGate)
                        {
                            if (!ReferenceEquals(_commitCancellation, cancellation)) return;
                            _commitCancellation = null;
                            // Keep the snapshot and pending-marker transition
                            // atomic so a new line cannot be counted twice.
                            CommitMergedReading();
                        }
                    });
                }
                catch (OperationCanceledException) { }
                finally { cancellation.Dispose(); }
            }, CancellationToken.None);
        }
    }

    private void AddRawLine(DateTimeOffset timestamp, string line)
    {
        _receivedMessages++;
        LastRawMessage = timestamp.ToString("HH:mm:ss") + " | " + line;
        OnPropertyChanged(nameof(MessageCount));
        if (RawPaused) return;
        _rawHistory.Add(LastRawMessage);
        RawText = string.Join(Environment.NewLine, _rawHistory.Snapshot());
    }

    private void CommitMergedReading()
    {
        if (!IsConnected || DemoMode || _isDisposing) return;
        Dictionary<Metric, double?> values;
        var received = DateTimeOffset.Now;
        DateTimeOffset measurementTime;
        bool scdFresh, senFresh;
        lock (_mergeGate)
        {
            values = new Dictionary<Metric, double?>(_mergedValues);
            measurementTime = _lastDataAt ?? received;
            scdFresh = _lastScd40At is { } scd && received - scd < TimeSpan.FromSeconds(25);
            senFresh = _lastSen55At is { } sen && received - sen < TimeSpan.FromSeconds(25);
        }
        if (!scdFresh) foreach (var metric in new[] { Metric.Co2, Metric.Temperature, Metric.Humidity }) values.Remove(metric);
        if (!senFresh) foreach (var metric in new[] { Metric.Pm1, Metric.Pm2_5, Metric.Pm4, Metric.Pm10, Metric.Voc, Metric.Nox, Metric.OutdoorTemperature, Metric.OutdoorHumidity }) values.Remove(metric);
        var reading = new AirQualityReading
        {
            ReceivedTimestamp = measurementTime,
            Sequence = ++_sequence,
            Co2 = Get(values, Metric.Co2), Pm1 = Get(values, Metric.Pm1), Pm2_5 = Get(values, Metric.Pm2_5),
            Pm4 = Get(values, Metric.Pm4), Pm10 = Get(values, Metric.Pm10), Voc = Get(values, Metric.Voc), Nox = Get(values, Metric.Nox),
            Temperature = Get(values, Metric.Temperature), Humidity = Get(values, Metric.Humidity),
            OutdoorTemperature = Get(values, Metric.OutdoorTemperature), OutdoorHumidity = Get(values, Metric.OutdoorHumidity),
            SensorStatus = CurrentDeviceDiagnostics is { HasError: true } ? "sensor_error"
                : scdFresh && senFresh && _connectedAt is { } connected && received - connected >= TimeSpan.FromMinutes(15) ? "normal" : "warming_up",
            ConnectionStatus = DemoMode ? AirQConnectionState.Demo : AirQConnectionState.Connected
        };
        CommitReading(reading);
    }

    private void CommitReading(AirQualityReading reading)
    {
        CurrentReading = reading;
        UpdateCards(reading);
        _history.Add(reading);
        EnsureCurrentChartDay(DateTimeOffset.Now);
        if (reading.ConnectionStatus != AirQConnectionState.Demo &&
            !reading.SensorStatus.Equals("demo", StringComparison.OrdinalIgnoreCase) &&
            Metrics.Any(metric => reading.Get(metric.Metric) is { } number && double.IsFinite(number)) &&
            reading.ReceivedTimestamp >= _dayStart && reading.ReceivedTimestamp < _nextDayStart)
        {
            _dayLiveReadings.Add(reading);
            // Normal live samples arrive in order. Append without sorting and rebuilding
            // an entire day's curves for every new measurement.
            if (!_dayRowsChanged && (_dayChartRows.Count == 0 || _dayChartRows[^1].ReceivedTimestamp < reading.ReceivedTimestamp))
                _dayChartRows.Add(reading);
            else _dayRowsChanged = true;
        }
        _statistics.Add(reading);
        RefreshStatistics();
        if (!ChartPaused) NotifyChartChanged();
        if (IsLogging) _ = WriteLoggedReadingAsync(reading);
    }

    private async Task WriteLoggedReadingAsync(AirQualityReading reading)
    {
        try
        {
            if (!await _logger.WriteAsync(reading)) return;
            _savedReadings++;
            _lastSavedAt = DateTimeOffset.Now;
            OnPropertyChanged(nameof(RecordingSummary));
            OnPropertyChanged(nameof(RecordingFile));
            OnPropertyChanged(nameof(RecordingHint));
        }
        catch (Exception exception)
        {
            LastError = "Messdaten konnten nicht gespeichert werden: " + exception.Message;
            AppErrorLog.Write(exception, "Messpunkt speichern");
            IsLogging = _logger.IsActive;
        }
    }

    private static double? Get(Dictionary<Metric, double?> values, Metric metric) => values.TryGetValue(metric, out var value) ? value : null;

    private void UpdateCards(AirQualityReading reading)
    {
        foreach (var card in SensorCards.Concat(PmCards)) card.Value = reading.Get(card.Metric);
        foreach (var row in LiveMetricRows) row.Value = reading.Get(row.Option.Metric);
    }

    private void ClearLiveReadings()
    {
        lock (_mergeGate)
        {
            _commitCancellation?.Cancel();
            _commitCancellation?.Dispose();
            _commitCancellation = null;
            _mergedValues.Clear();
            _lastDataAt = null;
            _lastScd40At = null;
            _lastSen55At = null;
        }
        CurrentReading = null;
        LastMeasurementText = "Noch keine aktuelle Messung";
        foreach (var card in SensorCards.Concat(PmCards)) card.Value = null;
        foreach (var row in LiveMetricRows) row.Value = null;
        RefreshStatistics();
        OnPropertyChanged(nameof(RecordingHint));
    }

    private void RefreshStatistics()
    {
        var now = DateTimeOffset.Now;
        var average = StatisticsService.CalculateAverage(_history.Snapshot(), now.AddMinutes(-30), now);
        foreach (var row in StatisticsRows)
        {
            var fresh = DemoMode || (IsConnected && ConnectionHealth.IsFresh(
                IsScd40Metric(row.Metric) ? _lastScd40At : _lastSen55At, now));
            row.Update(_statistics.Get(row.Metric), average?.Get(row.Metric), fresh ? CurrentReading?.Get(row.Metric) : null);
        }
    }

    private void NotifyChartChanged()
    {
        if (!ChartPaused) _chartNow = DateTimeOffset.Now;
        OnPropertyChanged(nameof(ChartRangeStart));
        OnPropertyChanged(nameof(ChartRangeEnd));
        OnPropertyChanged(nameof(ChartPoints));
        OnPropertyChanged(nameof(ChartSeries));
        OnPropertyChanged(nameof(ChartScaleHint));
        if (IsTodayChart) OnPropertyChanged(nameof(ChartHistoryStatus));
    }

    private IReadOnlyList<AirQualityReading> GetTodayRows()
    {
        if (_dayRowsChanged)
        {
            _dayChartRows = DailyChartHistory.Merge(_daySavedReadings.Concat(_dayLiveReadings), DateTimeOffset.Now).ToList();
            _dayRowsChanged = false;
        }
        return _dayChartRows;
    }

    private IReadOnlyList<AirQualityReading> GetChartRows()
    {
        if (_pausedChartRows is { } paused) return paused;
        if (IsTodayChart) return GetTodayRows();
        var cutoff = _chartNow.AddMinutes(-ChartMinutes);
        return _history.Snapshot().Where(row => row.ReceivedTimestamp >= cutoff && row.ReceivedTimestamp <= _chartNow).ToArray();
    }

    private void ShowTodayChart()
    {
        ChartPaused = false;
        EnsureCurrentChartDay(DateTimeOffset.Now);
        _isTodayChart = true;
        Settings.DefaultChartToday = true;
        _pausedChartRows = null;
        OnPropertyChanged(nameof(IsTodayChart));
        OnPropertyChanged(nameof(ChartRangeLabel));
        NotifyChartChanged();
        _ = LoadDayHistoryAsync();
    }

    private void EnsureCurrentChartDay(DateTimeOffset now)
    {
        if (now >= _dayStart && now < _nextDayStart) return;
        ResetDayHistory(now);
        NotifyChartChanged();
        if (IsTodayChart) _ = LoadDayHistoryAsync();
    }

    private void ResetDayHistory(DateTimeOffset now)
    {
        _dayHistoryCancellation?.Cancel();
        _dayHistoryCancellation = null;
        _isLoadingDayHistory = false;
        _dayHistoryError = null;
        (_dayStart, _nextDayStart) = DailyChartHistory.GetDayBounds(now);
        _chartNow = now;
        SetProperty(ref _chartPaused, false, nameof(ChartPaused));
        OnPropertyChanged(nameof(ChartPauseLabel));
        _dayLiveReadings.Clear();
        _daySavedReadings = Array.Empty<AirQualityReading>();
        _dayChartRows = new List<AirQualityReading>();
        _pausedChartRows = null;
        _dayRowsChanged = true;
        _lastDayHistoryAttempt = DateTimeOffset.MinValue;
    }

    private async Task LoadDayHistoryAsync()
    {
        if (_isDisposing || _isLoadingDayHistory) return;
        var now = DateTimeOffset.Now;
        var day = _dayStart;
        var folder = LoggingFolder;
        var cancellation = new CancellationTokenSource();
        _dayHistoryCancellation = cancellation;
        _isLoadingDayHistory = true;
        _lastDayHistoryAttempt = now;
        OnPropertyChanged(nameof(ChartHistoryStatus));
        try
        {
            var rows = await Task.Run(() => DailyChartHistory.LoadAsync(folder, now, cancellation.Token), cancellation.Token);
            if (_isDisposing || cancellation.IsCancellationRequested || day != _dayStart || folder != LoggingFolder) return;
            _daySavedReadings = rows;
            _dayRowsChanged = true;
            _dayHistoryError = null;
            // Keep a paused display fixed; new samples remain available on resume.
            if (!ChartPaused) NotifyChartChanged();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (!_isDisposing && !cancellation.IsCancellationRequested && day == _dayStart && folder == LoggingFolder)
                _dayHistoryError = exception.Message;
        }
        finally
        {
            if (ReferenceEquals(_dayHistoryCancellation, cancellation))
            {
                _dayHistoryCancellation = null;
                _isLoadingDayHistory = false;
                OnPropertyChanged(nameof(ChartHistoryStatus));
            }
            cancellation.Dispose();
        }
    }

    private void SetAllChartLines(bool visible)
    {
        foreach (var row in LiveMetricRows) row.IsVisible = visible;
        NotifyChartChanged();
    }

    private void OnConnectionClosed(object? sender, Exception? exception)
    {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (_manualDisconnect) return;
            ConnectionStatus = "VERBINDUNG VERLOREN";
            SystemStatus = "FEHLER";
            ClearLiveReadings();
            if (exception is not null) LastError = exception.Message;
        });
    }

    private async void StatusTick(object? sender, EventArgs e)
    {
        RaiseDiagnosticProperties();
        OnPropertyChanged(nameof(ConnectionDuration));
        OnPropertyChanged(nameof(ActivePort));
        OnPropertyChanged(nameof(ActiveBaud));
        var now = DateTimeOffset.Now;
        EnsureCurrentChartDay(now);
        if (IsTodayChart && !_isLoadingDayHistory && now - _lastDayHistoryAttempt >= TimeSpan.FromMinutes(1))
            _ = LoadDayHistoryAsync();
        if (_lastDataAt is { } measured)
        {
            var age = now - measured;
            LastMeasurementText = age.TotalSeconds < 1 ? "gerade eben" : $"vor {age.TotalSeconds:0} s";
        }

        Scd40Status = SensorStatus(_lastScd40At, now);
        Sen55Status = SensorStatus(_lastSen55At, now);
        ExpireStaleLiveValues(now);
        if (now - _lastChartAgeRefresh >= TimeSpan.FromSeconds(5))
        {
            _lastChartAgeRefresh = now;
            if (!ChartPaused) NotifyChartChanged();
            RefreshStatistics();
        }
        SystemStatus = DemoMode ? "DEMO" : IsConnected
            ? ConnectionHealth.SensorSummary(_connectedAt, _lastScd40At, _lastSen55At, now)
            : _isConnecting ? "VERBINDE…"
            : ConnectionStatus is "FEHLER" or "VERBINDUNG VERLOREN" ? "FEHLER" : "BEREIT";
        if (IsConnected && CurrentDeviceDiagnostics is { HasError: true }) SystemStatus = "SENSORFEHLER";
        else if (IsConnected && CurrentDeviceDiagnostics is { FanSpeedWarning: true }) SystemStatus = "SENSORWARNUNG";
        OnPropertyChanged(nameof(RecordingHint));
        if (!DemoMode && !_suppressAutoConnect && Settings.AutoReconnect && !_manualDisconnect && !_isConnecting && !_isRecovering && !_isDisposing &&
            IsConnected && ConnectionHealth.ShouldReconnectSilent(_connectedAt, _lastDataAt, _lastReconnectAttempt, now))
        {
            _lastReconnectAttempt = now;
            LastError = "Seit 60 Sekunden keine Messdaten. USB-Verbindung wird neu aufgebaut.";
            await ReconnectAsync();
        }
        else if (!DemoMode && !_suppressAutoConnect && Settings.AutoReconnect && !_manualDisconnect && !_isConnecting && !_isRecovering && !_isDisposing && !IsConnected && now - _lastReconnectAttempt > TimeSpan.FromSeconds(5))
        {
            _lastReconnectAttempt = now;
            RefreshPorts();
            if (Ports.Contains(SelectedPort)) await ConnectAsync();
        }
    }

    private static string SensorStatus(DateTimeOffset? timestamp, DateTimeOffset now) => ConnectionHealth.IsFresh(timestamp, now) ? "OK" : "KEINE DATEN";
    private static bool IsScd40Metric(Metric metric) => metric is Metric.Co2 or Metric.Temperature or Metric.Humidity;

    private void ExpireStaleLiveValues(DateTimeOffset now)
    {
        if (DemoMode || !IsConnected || CurrentReading is null) return;
        var scdFresh = ConnectionHealth.IsFresh(_lastScd40At, now);
        var senFresh = ConnectionHealth.IsFresh(_lastSen55At, now);
        if (scdFresh && senFresh) return;
        foreach (var card in SensorCards.Concat(PmCards))
            if (IsScd40Metric(card.Metric) ? !scdFresh : !senFresh) card.Value = null;
        foreach (var row in LiveMetricRows)
            if (IsScd40Metric(row.Option.Metric) ? !scdFresh : !senFresh) row.Value = null;
        if (!scdFresh && !senFresh) CurrentReading = null;
    }

    private async Task ApplyDemoModeAsync()
    {
        OnPropertyChanged(nameof(DemoBanner));
        OnPropertyChanged(nameof(HasDemoBanner));
        if (DemoMode)
        {
            _manualDisconnect = true;
            await _serial.DisconnectAsync();
            StartDemo();
        }
        else
        {
            _demoTimer.Stop();
            ClearLiveReadings();
            _manualDisconnect = false;
            ConnectionStatus = "GETRENNT";
            SystemStatus = "BEREIT";
            if (AutoReconnect) await ConnectAsync();
        }
        RaiseConnectionProperties();
    }

    private void StartDemo()
    {
        _demoStarted = DateTimeOffset.Now;
        _connectedAt = _demoStarted;
        ConnectionStatus = "DEMO";
        SystemStatus = "DEMO";
        _demoTimer.Start();
        DemoTick(null, EventArgs.Empty);
    }

    private void DemoTick(object? sender, EventArgs e)
    {
        if (!DemoMode) return;
        var t = (DateTimeOffset.Now - _demoStarted).TotalSeconds;
        double Wave(double center, double amplitude, double period, double offset = 0) => center + amplitude * Math.Sin((t + offset) / period);
        var reading = new AirQualityReading
        {
            ReceivedTimestamp = DateTimeOffset.Now, Sequence = ++_sequence,
            Co2 = Wave(720, 95, 18), Pm1 = Math.Max(0, Wave(2.1, 0.8, 10)), Pm2_5 = Math.Max(0, Wave(3.8, 1.4, 12)),
            Pm4 = Math.Max(0, Wave(4.4, 1.6, 13)), Pm10 = Math.Max(0, Wave(5.2, 2.0, 15)),
            Voc = Math.Max(0, Wave(91, 24, 20)), Nox = Math.Max(1, Wave(8, 4, 24)),
            OutdoorTemperature = Wave(22.4, 0.7, 35), OutdoorHumidity = Wave(46.8, 2.5, 31, 7),
            Temperature = Wave(27.8, 0.5, 38), Humidity = Wave(41.2, 2.0, 33, 4),
            SensorStatus = "demo", ConnectionStatus = AirQConnectionState.Demo
        };
        _lastDataAt = reading.ReceivedTimestamp;
        _lastScd40At = reading.ReceivedTimestamp;
        _lastSen55At = reading.ReceivedTimestamp;
        CommitReading(reading);
    }

    private void ClearRaw()
    {
        _rawHistory.Clear();
        RawText = string.Empty;
        LastRawMessage = "—";
    }

    private void SaveSettings()
    {
        try
        {
            Settings.LoggingFolder = ValidatedLoggingFolder();
            OnPropertyChanged(nameof(LoggingFolder));
            Settings.SelectedPort = SelectedPort;
            Settings.BaudRate = SelectedBaudRate;
            Settings.StartPage = SelectedPage;
            _settingsService.Save(Settings);
            SettingsStatus = $"Einstellungen gespeichert · {DateTime.Now:HH:mm} Uhr.";
        }
        catch (Exception exception)
        {
            SettingsStatus = "Einstellungen konnten nicht gespeichert werden: " + exception.Message;
            LastError = SettingsStatus;
            AppErrorLog.Write(exception, "Einstellungen speichern");
            return;
        }
        try { AutoStartService.SetEnabled(Settings.StartWithWindows); }
        catch (Exception exception)
        {
            SettingsStatus = "Einstellungen gespeichert; Windows-Autostart konnte nicht geändert werden: " + exception.Message;
            LastError = SettingsStatus;
            AppErrorLog.Write(exception, "Windows-Autostart ändern");
        }
    }

    private string ValidatedLoggingFolder()
    {
        if (string.IsNullOrWhiteSpace(LoggingFolder) || !Path.IsPathFullyQualified(LoggingFolder))
            throw new IOException("Bitte einen vollständigen Speicherordner über AUSWÄHLEN festlegen.");
        return Path.GetFullPath(LoggingFolder.Trim());
    }

    private void ChooseLoggingFolder()
    {
        if (IsLogging) return;
        using var picker = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Ordner für AirQ-Messdaten auswählen",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(LoggingFolder) ? LoggingFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            LoggingFolder = picker.SelectedPath;
            SettingsStatus = "Neuer Speicherordner gewählt. EINSTELLUNGEN SPEICHERN übernimmt die Auswahl.";
        }
    }

    private void OpenLoggingFolder()
    {
        try
        {
            var folder = ValidatedLoggingFolder();
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception exception) { LastError = "Speicherordner konnte nicht geöffnet werden: " + exception.Message; }
    }

    private void OpenErrorLog()
    {
        try
        {
            var path = AppErrorLog.LogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Process.Start(new ProcessStartInfo(File.Exists(path) ? path : Path.GetDirectoryName(path)!) { UseShellExecute = true });
        }
        catch (Exception exception) { LastError = "Fehlerprotokoll konnte nicht geöffnet werden: " + exception.Message; }
    }

    private void CopyDiagnostics()
    {
        try
        {
            System.Windows.Clipboard.SetText($"AirQ Live · {DateTime.Now:dd.MM.yyyy HH:mm:ss}\nVerbindung: {ConnectionStatus} · {ActivePort} · {ActiveBaud} Baud\n" +
                $"SCD40: {Scd40Status} · SEN55: {Sen55Status}\nLetzte Messung: {LastMeasurementText}\n" +
                $"Aufzeichnung: {LoggingStatus}\n{RecordingSummary}\nDatei: {RecordingFile}\n" +
                $"Empfangene Nachrichten: {MessageCount} · ungültige Zeilen: {ParserErrorCount}\nLetzter Fehler: {LastError}\n" +
                $"Gerätediagnose: {GasDiagnosticStatus}\n{DeviceDiagnosticDetails}");
            DiagnosticActionStatus = "Diagnose wurde in die Zwischenablage kopiert.";
        }
        catch (Exception exception) { LastError = "Diagnose konnte nicht kopiert werden: " + exception.Message; }
    }

    public string DiagnosticActionStatus { get => _diagnosticActionStatus; private set => SetProperty(ref _diagnosticActionStatus, value); }

    private void RaiseConnectionProperties()
    {
        RaiseDiagnosticProperties();
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(CanEditConnectionSettings));
        OnPropertyChanged(nameof(ActivePort));
        OnPropertyChanged(nameof(ActiveBaud));
        OnPropertyChanged(nameof(RecordingHint));
        ConnectCommand.RaiseCanExecuteChanged();
        DisconnectCommand.RaiseCanExecuteChanged();
    }

    private void RaiseDiagnosticProperties()
    {
        OnPropertyChanged(nameof(GasDiagnosticStatus));
        OnPropertyChanged(nameof(DeviceDiagnosticStatus));
        OnPropertyChanged(nameof(DeviceDiagnosticDetails));
    }

    private static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}"
        : $"{duration.Minutes:00}:{duration.Seconds:00}";

    public void SaveOnExit() => SaveSettings();

    private AssistantContext BuildAssistantContext(string question)
    {
        var context = AirQualityContextBuilder.Build(Project.AnalysisMinutes,
            Project.SelectedSeries?.Id ?? "", Project.SelectedSeries?.Name ?? "Keine Messreihe gewählt",
            DateOnly.FromDateTime(Project.SelectedDate ?? Project.Today),
            Project.DataQualitySummary + " " + Project.DataQualityDetails, question, LoggingFolder);
        if (System.Text.RegularExpressions.Regex.IsMatch(question, "langfrist|woche|vergleich|tage|vorher|gestern", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && !string.IsNullOrWhiteSpace(Project.RecentDaysSummary))
            context = context with { DataPrompt = context.DataPrompt + "\n" + Project.RecentDaysSummary,
                SourceText = context.SourceText + " · Vergleich mit vorigen 7 Tagen" };
        return context;
    }

    private void OnProjectContextChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectViewModel.SelectedDate) or nameof(ProjectViewModel.SelectedSeries)
            or nameof(ProjectViewModel.AnalysisMinutes) or nameof(ProjectViewModel.DataQualityDetails) or nameof(ProjectViewModel.RecentDaysSummary))
            Assistant.RefreshContext();
    }

    public async ValueTask DisposeAsync()
    {
        _isDisposing = true;
        Project.PropertyChanged -= OnProjectContextChanged;
        Assistant.Dispose();
        _assistantService.Dispose();
        Project.Dispose();
        _statusTimer.Stop();
        _demoTimer.Stop();
        _commitCancellation?.Cancel();
        _commitCancellation?.Dispose();
        _dayHistoryCancellation?.Cancel();
        SaveSettings();
        try { await _logger.DisposeAsync(); }
        finally { await _serial.DisposeAsync(); }
    }
}


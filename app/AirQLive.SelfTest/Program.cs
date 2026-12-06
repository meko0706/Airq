using AirQLive.Core.Models;
using AirQLive.Core.Services;

var failures = new List<string>();
var passed = 0;

void Check(bool condition, string name)
{
    if (condition) { passed++; Console.WriteLine($"PASS  {name}"); }
    else { failures.Add(name); Console.WriteLine($"FAIL  {name}"); }
}

var parser = new AirQualityParser();
var now = new DateTimeOffset(2026, 9, 22, 18, 35, 53, TimeSpan.FromHours(2));

Check(ConnectionHealth.SensorSummary(now.AddSeconds(-10), now.AddSeconds(-2), now.AddSeconds(-3), now) == "OK" &&
    ConnectionHealth.SensorSummary(now.AddSeconds(-10), now.AddSeconds(-2), now.AddSeconds(-30), now) == "TEILDATEN" &&
    ConnectionHealth.SensorSummary(now.AddSeconds(-10), null, null, now) == "STARTPHASE" &&
    ConnectionHealth.SensorSummary(now.AddSeconds(-30), null, null, now) == "DATEN FEHLEN",
    "Systemstatus unterscheidet beide Sensoren, Teildaten und fehlende Daten");
Check(!ConnectionHealth.ShouldReconnectSilent(now.AddSeconds(-59), null, now.AddSeconds(-90), now) &&
    ConnectionHealth.ShouldReconnectSilent(now.AddSeconds(-61), null, now.AddSeconds(-90), now) &&
    !ConnectionHealth.ShouldReconnectSilent(now.AddSeconds(-90), now.AddSeconds(-20), now.AddSeconds(-90), now) &&
    !ConnectionHealth.ShouldReconnectSilent(now.AddSeconds(-90), null, now.AddSeconds(-10), now),
    "Stumme USB-Verbindung wird erst nach 60 Sekunden und mit Abstand neu verbunden");
Check(ChartContinuity.ShouldJoin(now, now.AddSeconds(10)) &&
    ChartContinuity.ShouldJoin(now, now.AddSeconds(30)) &&
    !ChartContinuity.ShouldJoin(now, now.AddSeconds(31)) &&
    !ChartContinuity.ShouldJoin(now.AddSeconds(10), now) &&
    ChartContinuity.NearSample(now, now.AddSeconds(15)) &&
    !ChartContinuity.NearSample(now, now.AddSeconds(16)),
    "Live-Diagramm verbindet und deutet keine Werte über längere Messlücken");

var scd = parser.Parse("[ 7362][I][AirQUserDemo.ino:513] mainApp(): SCD40: CO2=845 ppm, temperature=31.46 C, humidity=33.01 %", now);
Check(scd is not null && scd.ContainsScd40Data && scd.Values[Metric.Co2] == 845 && scd.Values[Metric.Temperature] == 31.46 && scd.Values[Metric.Humidity] == 33.01, "echte SCD40-Zeile");

var sen = parser.Parse("[ 7367][I][AirQUserDemo.ino:517] mainApp(): SEN55: PM2.5=5.00 ug/m3, VOC=0.00, NOx=nan, temperature_outside=22.80 C, humidity_outside=45.20 %", now);
Check(sen is not null && sen.ContainsSen55Data && sen.Values[Metric.Pm2_5] == 5 && sen.Values[Metric.Voc] == 0 && sen.Values.ContainsKey(Metric.Nox) && sen.Values[Metric.Nox] is null && sen.Values[Metric.OutdoorTemperature] == 22.8 && sen.Values[Metric.OutdoorHumidity] == 45.2, "echte SEN55-Zeile mit Außenklima");

var complete = parser.Parse("SEN55: PM1.0=2.1, PM2.5=3.8, PM4.0=4.4, PM10=5.2, VOC=91, NOx=1", now);
Check(complete is not null && complete.Values[Metric.Pm1] == 2.1 && complete.Values[Metric.Pm4] == 4.4 && complete.Values[Metric.Pm10] == 5.2, "PM1/PM4/PM10 unterscheiden");

var json = parser.Parse("{\"scd40\":{\"co2\":724,\"temperature\":28.4,\"humidity\":41.8},\"sen55\":{\"pm2_5\":3.8,\"voc\":91,\"nox\":1,\"temperature\":22.4,\"humidity\":46.8}}", now);
Check(json is not null && json.ContainsScd40Data && json.ContainsSen55Data && json.Values[Metric.Co2] == 724 && json.Values[Metric.Pm2_5] == 3.8 && json.Values[Metric.Temperature] == 28.4 && json.Values[Metric.OutdoorTemperature] == 22.4, "verschachteltes JSON trennt innen und außen");

Check(parser.Parse("received_timestamp,sequence,co2,pm1,pm2_5,pm4,pm10,voc,nox,temperature_internal,humidity_internal,temperature_outside,humidity_outside", now) is null, "CSV-Kopf erkannt");
var csv = parser.Parse("2026-09-22 18:35:05,120,724,2.1,3.8,4.4,5.2,91,1,28.4,41.8,22.4,46.8", now);
Check(csv is not null && csv.Values[Metric.Co2] == 724 && csv.Values[Metric.Pm10] == 5.2 && csv.Values[Metric.Humidity] == 41.8 && csv.Values[Metric.OutdoorHumidity] == 46.8, "CSV-Datenzeile mit Innen- und Außenklima");
Check(parser.Parse("ESP-ROM:esp32s3-20210327", now) is null, "Startmeldung wird ignoriert");
Check(parser.Parse("SEN55: PM2.5=kaputt", now) is null, "ungültige Sensorzeile verworfen");

var buffer = new BoundedBuffer<int>(10);
for (var i = 0; i < 25; i++) buffer.Add(i);
Check(buffer.Count == 10 && buffer.Snapshot()[0] == 15 && buffer.Snapshot()[^1] == 24, "Ringpuffer bleibt begrenzt");

var stats = new StatisticsService();
foreach (var value in new[] { 500d, 700d, 900d }) stats.Add(new AirQualityReading { ReceivedTimestamp = now, Co2 = value });
var co2Stats = stats.Get(Metric.Co2);
Check(co2Stats is { Minimum: 500, Average: 700, Maximum: 900, Count: 3 }, "Session-Statistik");

var averageRows = new[]
{
    new AirQualityReading { ReceivedTimestamp = now.AddMinutes(-20), Sequence = 1, Co2 = 600, Pm2_5 = 2 },
    new AirQualityReading { ReceivedTimestamp = now.AddMinutes(-10), Sequence = 2, Co2 = 800, Pm2_5 = 4 }
};
var rolling = StatisticsService.CalculateAverage(averageRows, now.AddMinutes(-30), now);
Check(rolling?.Co2 == 700 && rolling.Pm2_5 == 3, "30-Minuten-Mittelwert");

var testDirectory = Path.Combine(Path.GetTempPath(), "AirQLive-SelfTest-" + Guid.NewGuid().ToString("N"));
try
{
    await using var logger = new CsvLogger();
    await logger.StartAsync(testDirectory, CsvFileMode.Daily);
    await logger.WriteAsync(new AirQualityReading { ReceivedTimestamp = now, Sequence = 1, Co2 = 724, Pm2_5 = 3.8, Nox = null, Temperature = 28.4, OutdoorTemperature = 22.4, ConnectionStatus = AirQConnectionState.Connected });
    // Daily logging selects the measurement date on the first write. The
    // sample date is intentionally fixed and need not be today's date.
    var logPath = logger.CurrentPath!;
    await logger.StopAsync();
    await logger.StartAsync(testDirectory, CsvFileMode.Daily);
    await logger.WriteAsync(new AirQualityReading { ReceivedTimestamp = now.AddSeconds(10), Sequence = 2, Co2 = 725, ConnectionStatus = AirQConnectionState.Connected });
    await logger.StopAsync();
    var lines = File.ReadAllLines(logPath);
    Check(lines.Length == 3 && lines.Count(line => line.StartsWith("received_timestamp", StringComparison.Ordinal)) == 1, "CSV wird angehängt und Kopf nicht dupliziert");
    Check(lines.Length >= 2 && lines[0].Contains("temperature_internal") && lines[0].Contains("temperature_outside") && lines[1].Contains("\"28.4\"") && lines[1].Contains("\"22.4\""), "CSV trennt Innen- und Außenklima");
}
finally
{
    if (Directory.Exists(testDirectory)) Directory.Delete(testDirectory, true);
}

await CsvLoggerTests.RunAsync(Check);
await DailyChartHistoryTests.RunAsync(Check);
await LocalAssistantTests.Run(Check);
await LocalDayAnalysisTests.RunAsync(Check);
SerialQualityTests.Run(Check);
AssistantContextTests.Run(Check);
ResearchTests.Run(Check);
LearnedRoomTests.Run(Check);
LearnedExplanationTests.Run(Check);
ForestValidationTests.Run(Check);
ContextLearningTests.Run(Check);
ModelArchiveTests.Run(Check);
ReportExplanationMigrationTests.Run(Check);
DailyLearningTests.Run(Check);
EventHypothesisTests.Run(Check);
ScenarioInterpretationTests.Run(Check);
DayAnalysisPresentationTests.Run(Check);
DiagnosticTests.Run(Check);
MeasurementCoverageTests.Run(Check);
Console.WriteLine();
Console.WriteLine($"{passed} Tests bestanden, {failures.Count} fehlgeschlagen.");
if (failures.Count > 0)
{
    Console.WriteLine(string.Join(Environment.NewLine, failures));
    Environment.ExitCode = 1;
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AirQLive.Core.Models;

namespace AirQLive.Core.Services;

public sealed partial class AirQualityParser
{
    private string[]? _csvHeader;

    public ReadingPatch? Parse(string? line, DateTimeOffset? receivedAt = null)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var timestamp = receivedAt ?? DateTimeOffset.Now;
        var trimmed = line.Trim();

        // The installed firmware writes complete decimal fields and ends its
        // sensor log with a percent sign. A damaged serial line may still
        // contain a plausible numeric prefix (VOC=138.00 becoming VOC=1).
        // Do not merge any part of such a frame into the next measurement.
        if (!IsCompleteFirmwareSensorLine(trimmed)) return null;

        var json = ParseJson(trimmed, timestamp);
        if (json?.HasValues == true) return json;

        var text = ParseKeyValues(trimmed, timestamp);
        if (text?.HasValues == true) return text;

        return ParseCsv(trimmed, timestamp);
    }

    private static ReadingPatch? ParseKeyValues(string line, DateTimeOffset timestamp)
    {
        var patch = new ReadingPatch { ReceivedTimestamp = timestamp };
        var lower = line.ToLowerInvariant();
        patch.ContainsScd40Data = lower.Contains("scd40", StringComparison.Ordinal);
        patch.ContainsSen55Data = lower.Contains("sen55", StringComparison.Ordinal);

        foreach (Match match in KeyValueRegex().Matches(line))
        {
            var key = match.Groups["key"].Value;
            if (!TryMapMetric(key, out var metric)) continue;
            patch.Values[metric] = ParseNumber(match.Groups["value"].Value);
            MarkSource(patch, metric, lower);
        }

        return patch.HasValues ? patch : null;
    }

    private static bool IsCompleteFirmwareSensorLine(string line)
    {
        if (!line.Contains("AirQUserDemo.ino", StringComparison.OrdinalIgnoreCase)) return true;
        var sen55 = line.Contains("SEN55:", StringComparison.OrdinalIgnoreCase);
        var scd40 = line.Contains("SCD40:", StringComparison.OrdinalIgnoreCase);
        if (!sen55 && !scd40) return true;
        if (!line.EndsWith('%')) return false;

        var found = new HashSet<Metric>();
        foreach (Match match in KeyValueRegex().Matches(line))
        {
            if (!TryMapMetric(match.Groups["key"].Value, out var metric)) continue;
            var value = match.Groups["value"].Value;
            if (metric == Metric.Co2)
            {
                if (!IntegerFirmwareValue().IsMatch(value)) return false;
            }
            else if (!DecimalFirmwareValue().IsMatch(value) &&
                     !value.Equals("nan", StringComparison.OrdinalIgnoreCase)) return false;
            found.Add(metric);
        }
        return sen55 ? found.Contains(Metric.Voc) && found.Contains(Metric.OutdoorHumidity)
            : found.Contains(Metric.Co2) && found.Contains(Metric.Humidity);
    }

    private static ReadingPatch? ParseJson(string line, DateTimeOffset timestamp)
    {
        if (!line.StartsWith('{') && !line.StartsWith('[')) return null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var patch = new ReadingPatch { ReceivedTimestamp = timestamp };
            VisitJson(document.RootElement, patch, string.Empty);
            return patch.HasValues ? patch : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void VisitJson(JsonElement element, ReadingPatch patch, string context)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var nextContext = string.IsNullOrEmpty(context) ? property.Name : $"{context}.{property.Name}";
                var name = property.Name.ToLowerInvariant();
                if (name.Contains("scd40")) patch.ContainsScd40Data = true;
                if (name.Contains("sen55")) patch.ContainsSen55Data = true;

                if (TryMapMetric(property.Name, out var metric) && TryJsonNumber(property.Value, out var value))
                {
                    if (metric == Metric.Temperature && nextContext.Contains("sen55", StringComparison.OrdinalIgnoreCase)) metric = Metric.OutdoorTemperature;
                    if (metric == Metric.Humidity && nextContext.Contains("sen55", StringComparison.OrdinalIgnoreCase)) metric = Metric.OutdoorHumidity;
                    patch.Values[metric] = value;
                    MarkSource(patch, metric, nextContext.ToLowerInvariant());
                }
                else if (name is "timestamp" or "device_timestamp" && TryJsonTimestamp(property.Value, out var deviceTime))
                {
                    patch.DeviceTimestamp = deviceTime;
                }
                else
                {
                    VisitJson(property.Value, patch, nextContext);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) VisitJson(item, patch, context);
        }
    }

    private ReadingPatch? ParseCsv(string line, DateTimeOffset timestamp)
    {
        if (!line.Contains(',') || line.Contains('=')) return null;
        var columns = SplitCsv(line);
        if (columns.Length < 2) return null;

        if (columns.Any(column => TryMapMetric(column, out _)))
        {
            _csvHeader = columns.Select(NormalizeKey).ToArray();
            return null;
        }

        if (_csvHeader is null || _csvHeader.Length != columns.Length) return null;
        var patch = new ReadingPatch { ReceivedTimestamp = timestamp };
        for (var i = 0; i < columns.Length; i++)
        {
            if (!TryMapMetric(_csvHeader[i], out var metric)) continue;
            patch.Values[metric] = ParseNumber(columns[i]);
            MarkSource(patch, metric, _csvHeader[i]);
        }
        return patch.HasValues ? patch : null;
    }

    private static string[] SplitCsv(string line) => line.Split(',').Select(x => x.Trim().Trim('"')).ToArray();

    private static bool TryJsonNumber(JsonElement element, out double? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var number))
        {
            value = double.IsFinite(number) ? number : null;
            return true;
        }
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind == JsonValueKind.String)
        {
            value = ParseNumber(element.GetString());
            return true;
        }
        return false;
    }

    private static bool TryJsonTimestamp(JsonElement element, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (element.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(element.GetString(), out timestamp)) return true;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var unix))
        {
            timestamp = DateTimeOffset.FromUnixTimeSeconds(unix);
            return true;
        }
        return false;
    }

    private static double? ParseNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim().Replace(',', '.');
        if (raw.Equals("nan", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("null", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("n/a", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("inf", StringComparison.OrdinalIgnoreCase)) return null;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;
    }

    private static void MarkSource(ReadingPatch patch, Metric metric, string context)
    {
        if (context.Contains("scd40", StringComparison.OrdinalIgnoreCase) || metric == Metric.Co2) patch.ContainsScd40Data = true;
        if (context.Contains("sen55", StringComparison.OrdinalIgnoreCase) || metric is Metric.Pm1 or Metric.Pm2_5 or Metric.Pm4 or Metric.Pm10 or Metric.Voc or Metric.Nox or Metric.OutdoorTemperature or Metric.OutdoorHumidity) patch.ContainsSen55Data = true;
    }

    private static bool TryMapMetric(string key, out Metric metric)
    {
        var raw = key.Trim().ToLowerInvariant().Replace("_", ".", StringComparison.Ordinal);
        if (raw is "pm1.0" or "pm1p0") { metric = Metric.Pm1; return true; }
        if (raw is "pm2.5" or "pm2p5") { metric = Metric.Pm2_5; return true; }
        if (raw is "pm4.0" or "pm4p0") { metric = Metric.Pm4; return true; }
        if (raw is "pm10.0" or "pm10p0") { metric = Metric.Pm10; return true; }
        var normalized = NormalizeKey(key);
        switch (normalized)
        {
            case "co2": case "carbondioxide": metric = Metric.Co2; return true;
            case "pm1": case "pm1p0": case "massconcentrationpm1p0": metric = Metric.Pm1; return true;
            case "pm25": case "pm2p5": case "massconcentrationpm2p5": metric = Metric.Pm2_5; return true;
            case "pm4": case "pm40": case "pm4p0": case "massconcentrationpm4p0": metric = Metric.Pm4; return true;
            case "pm10": case "pm100": case "pm10p0": case "massconcentrationpm10p0": metric = Metric.Pm10; return true;
            case "voc": case "vocindex": metric = Metric.Voc; return true;
            case "nox": case "noxindex": metric = Metric.Nox; return true;
            case "temperature": case "temp": case "ambienttemperature": metric = Metric.Temperature; return true;
            case "humidity": case "rh": case "relativehumidity": case "ambienthumidity": metric = Metric.Humidity; return true;
            case "temperatureoutside": case "outsidetemperature": case "sen55temperature": metric = Metric.OutdoorTemperature; return true;
            case "humidityoutside": case "outsidehumidity": case "sen55humidity": metric = Metric.OutdoorHumidity; return true;
            case "temperatureinternal": case "internaltemperature": case "scd40temperature": metric = Metric.Temperature; return true;
            case "humidityinternal": case "internalhumidity": case "scd40humidity": metric = Metric.Humidity; return true;
            default: metric = default; return false;
        }
    }

    private static string NormalizeKey(string key)
    {
        var chars = key.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    [GeneratedRegex(@"(?<key>[A-Za-z][A-Za-z0-9_.-]*)\s*[:=]\s*(?<value>[+-]?(?:\d+(?:[.,]\d+)?|nan|null|n/a|inf))(?=$|[\s,;%)])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueRegex();

    [GeneratedRegex(@"^\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerFirmwareValue();

    [GeneratedRegex(@"^[+-]?\d+\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalFirmwareValue();
}

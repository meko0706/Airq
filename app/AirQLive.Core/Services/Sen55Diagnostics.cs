using System.Globalization;
using System.Text.RegularExpressions;

namespace AirQLive.Core.Services;

public sealed record Sen55Diagnostics(DateTimeOffset ReceivedAt, uint? Status, ushort StatusError,
    ushort RawError, ushort? RawNox, ushort? RawVoc, uint UptimeSeconds, string Model, string Firmware)
{
    public bool GasError => Status.HasValue && (Status.Value & (1u << 7)) != 0;
    public bool HasError => Status.HasValue && (Status.Value & 0xF0u) != 0;
    public bool FanSpeedWarning => Status.HasValue && (Status.Value & (1u << 21)) != 0;
    public bool Cleaning => Status.HasValue && (Status.Value & (1u << 19)) != 0;
    public bool IsFresh(DateTimeOffset now) => now >= ReceivedAt && now - ReceivedAt <= TimeSpan.FromSeconds(30);
    public string GasSummary => Status is null ? $"Nicht geprüft: Status-Lesefehler {StatusError}"
        : !Model.Equals("SEN55", StringComparison.OrdinalIgnoreCase) ? "NOx-Sensormodell nicht bestätigt"
        : GasError ? "Interner Gas-Sensorfehler gemeldet (VOC/NOx)" : "Kein interner Gas-Sensorfehler gemeldet";
    public string DeviceSummary
    {
        get
        {
            if (Status is null) return $"Status konnte nicht gelesen werden (Fehler {StatusError}).";
            var messages = new List<string>();
            if (GasError) messages.Add("Gas-Sensorfehler (VOC/NOx)");
            if ((Status.Value & (1u << 6)) != 0) messages.Add("Interner Temperatur-/Feuchte-Kommunikationsfehler");
            if ((Status.Value & (1u << 5)) != 0) messages.Add("Laserfehler");
            if ((Status.Value & (1u << 4)) != 0) messages.Add("Lüfterfehler");
            if (FanSpeedWarning) messages.Add("Warnung: Lüfterdrehzahl ausserhalb des Bereichs");
            if (Cleaning) messages.Add("Lüfterreinigung aktiv (Information)");
            return messages.Count == 0 ? "Keine dokumentierten Fehler oder Warnungen gemeldet." : string.Join(" · ", messages);
        }
    }
    public static Sen55Diagnostics? Parse(string line, DateTimeOffset receivedAt)
    {
        const string marker = "SEN55_DIAG:";
        var start = line.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return null;
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(line[(start + marker.Length)..], @"(?<key>[a-z_]+)=(?<value>[^\s,]+)"))
            if (!fields.TryAdd(match.Groups["key"].Value, match.Groups["value"].Value)) return null;
        string Get(string key) => fields.GetValueOrDefault(key, "");
        if (!ushort.TryParse(Get("status_error"), out var statusError) || !ushort.TryParse(Get("raw_error"), out var rawError)
            || !uint.TryParse(Get("uptime_s"), out var uptime)) return null;
        var statusToken = Get("status");
        if (!statusToken.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
            !uint.TryParse(statusToken.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var status)) return null;
        ushort? Raw(string key)
        {
            return rawError == 0 && ushort.TryParse(Get(key), out var value) && value != 0xffff
                && (key != "raw_nox" || value != 0x7fff) ? value : null;
        }
        return new(receivedAt, statusError == 0 ? status : null, statusError, rawError,
            Raw("raw_nox"), Raw("raw_voc"), uptime, Get("model"), Get("firmware"));
    }
}

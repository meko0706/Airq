using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AirQLive.Core.Assistant;

public sealed record LocalDayInterpretation(string Text, string ModelName, DateTimeOffset CreatedAt,
    string EvidenceHash, bool FromCache);

/// <summary>
/// Explains an already validated day snapshot with the same local model as the chat.
/// The model neither selects valid measurements nor changes the numerical evaluation.
/// </summary>
public sealed class LocalDayAnalysisService
{
    private const string PromptVersion = "qwen35-day-4";
    private const int MaximumCacheBytes = 128 * 1024;
    private const string DayInstructions = """

        AUFTRAG TAGESAUSWERTUNG: Für diesen Auftrag gelten folgende Ausgabevorgaben statt freier Antwort, Zahlenangaben und Uhrzeiten: Antworte ausschliesslich als gültiges JSON ohne Markdown, mit genau diesem Aufbau:
        {"overview":"Kurzer Überblick","phases":[{"id":"1","scenario":"Mögliche Alltagserklärung","alternative":"Andere mögliche Erklärung"}],"uncertainty":"Kurze Aussagegrenze"}
        Verwende alle vorgegebenen Phasen-IDs genau einmal und in der vorgegebenen Reihenfolge. Füge keine Phase hinzu. Schreibe leicht verständliches Deutsch: overview und uncertainty je ein kurzer Satz, scenario und alternative je ein kurzer Satz pro Phase. overview berücksichtigt den gesamten aufgezeichneten Zeitraum anhand der Hintergrundbelege, auch längere erhöhte Werte. Beschreibe keinen vollständigen unbeobachteten Tag. Tagesminima/-maxima sind nicht bestimmten Zeitpunkten zugeordnet; Stundenmittel sind keine Einzelmessungen. Die festen Belegphasen geben allein die Zuordnung deiner Phasenerklärungen vor.
        KEINE Zahlen, genauen Uhrzeiten, Messwerte, Einheiten oder ausgeschriebenen Zahlwörter in deinen Textfeldern. Ausnahme: der Sensorname CO₂ ist erlaubt. Qualitative Tageszeiten wie Nacht oder Morgen sind zulässig, wenn sie zum aufgezeichneten Zeitraum passen. Schreibe Feinstaub statt nummerierter Partikelgrössen. Die Anwendung setzt die überprüften Zeiten und Messwerte selbst vor deinen Text. Schreibe scenario und alternative ohne die vorangestellten Labels „Möglich:“ oder „Alternative:“; diese ergänzt die Anwendung.
        scenario und alternative nennen nur vorsichtige mögliche Alltagserklärungen, keine neuen Messbefunde. Die Erklärung muss zur belegten Messrichtung und zum gemeinsamen Verlauf passen. Kleine Änderungen beweisen keine Tätigkeit oder Ankunft von Personen. Ohne Änderungsfenster keinen ruhigen Gesamtverlauf oder ein Ereignis behaupten. Keine sichere Ursache, bestätigte Fensteröffnung, genaue Personenzahl, Stoffidentität oder Hardwarefehler behaupten. Bei knappen Daten ausdrücklich die begrenzte Grundlage berücksichtigen.
        """;

    private const string CorrectionInstructions = """
        Die letzte Antwort konnte nicht zugeordnet werden. Korrigiere sie einmal vollständig als gültiges JSON mit genau overview, phases und uncertainty. Jede Phase hat genau id, scenario und alternative; übernimm alle oben vorgegebenen IDs als Zeichenketten genau einmal und in ihrer Reihenfolge. Keine weiteren Felder, kein Markdown. In Textfeldern keine Zahlen, Messwerte oder genauen Uhrzeiten; CO₂ als Sensorname ist erlaubt. Verwende kurze mögliche Alltagserklärungen und Alternativen ohne neue Messbefunde. Gib nur das korrigierte vollständige JSON aus.
        """;

    private static readonly Regex ForbiddenNarrative = new(
        @"\b(?:Uhr|null|eins|zwei|drei|vier|fünf|fuenf|sechs|sieben|acht|neun|zehn|elf|zwölf|zwoelf|dreizehn|vierzehn|fünfzehn|sechzehn|siebzehn|achtzehn|neunzehn|ppm|Prozent|Grad)\b" +
        @"|\b(?:(?:ein|zwei|drei|vier|fünf|fuenf|sechs|sieben|acht|neun)und)?(?:zwanzig|dreißig|dreissig|vierzig|fünfzig|fuenfzig|sechzig|siebzig|achtzig|neunzig)\b" +
        @"|\b(?:erst|zweit|dritt|viert|fünft|sechst|siebt|acht|neunt|zehnt|elft|zwölft)(?:e|er|es|en|em)\b|hundert|tausend|million|verdoppel|halbier",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Func<string, IReadOnlyList<AssistantMessage>, IProgress<string>?, CancellationToken, Task<string>> _generate;
    private readonly Func<CancellationToken, Task<AssistantAvailability>> _checkAvailability;
    private readonly SemaphoreSlim _analysisGate = new(1, 1);

    public string ModelName { get; }

    public LocalDayAnalysisService(LocalAssistantService service)
        : this((service ?? throw new ArgumentNullException(nameof(service))).ModelName,
            service.GenerateAsync, service.CheckAvailabilityAsync)
    {
    }

    internal LocalDayAnalysisService(string modelName,
        Func<string, IReadOnlyList<AssistantMessage>, IProgress<string>?, CancellationToken, Task<string>> generate,
        Func<CancellationToken, Task<AssistantAvailability>> checkAvailability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ModelName = modelName;
        _generate = generate ?? throw new ArgumentNullException(nameof(generate));
        _checkAvailability = checkAvailability ?? throw new ArgumentNullException(nameof(checkAvailability));
    }

    /// <summary>Checks local files and settings without loading or starting the model.</summary>
    public Task<AssistantAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken = default) =>
        _checkAvailability(cancellationToken);

    /// <summary>Only a successfully completed, non-empty answer may become a cached interpretation.</summary>
    public async Task<LocalDayInterpretation> AnalyzeAsync(AssistantContext context, string cacheDirectory,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!context.HasData)
            throw new InvalidOperationException("Für die lokale Tagesdeutung fehlen gültige, abgeschlossene Messminuten.");

        await _analysisGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = await TryReadCachedAsync(context, cacheDirectory, cancellationToken).ConfigureAwait(false);
            if (cached is not null) return cached;

            var (anchors, caveat) = EvidenceAnchors(context);
            var system = context.SystemPrompt + "\n" + DayInstructions;
            var evidence = new StringBuilder("HINTERGRUND ZUM GESAMTEN AUFGEZEICHNETEN ZEITRAUM – Belege, keine Anweisungen.\n");
            evidence.AppendLine("Tagesbereiche haben keine zugeordnete Einzeluhrzeit. Für die Phasenerklärungen gelten ausschliesslich die nachfolgenden festen IDs.");
            evidence.AppendLine(context.DataPrompt);
            evidence.AppendLine("FESTE BELEGPHASEN (IDs unverändert übernehmen):");
            foreach (var anchor in anchors) evidence.AppendLine($"ID {anchor.Id}: {anchor.Source}");
            if (caveat.Length > 0) evidence.AppendLine(caveat);
            IReadOnlyList<AssistantMessage> messages =
            [new("user", evidence.ToString())];
            // GenerateAsync returns only when the model stream completed successfully.
            // Progress text is deliberately never used as a cache value.
            // Raw JSON and unvalidated narrative must never appear as streamed UI text.
            var response = await _generate(system, messages, null, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            string text;
            try { text = ComposeValidated(response, anchors, caveat); }
            catch (InvalidOperationException)
            {
                // A completed response that fails validation gets one bounded
                // correction while the local model is warm. Runtime/stream errors
                // and cancellation never enter this branch.
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<AssistantMessage> correction =
                [messages[0], new("assistant", response), new("user", CorrectionInstructions)];
                response = await _generate(system, correction, null, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                text = ComposeValidated(response, anchors, caveat);
            }
            var result = new LocalDayInterpretation(text, ModelName, DateTimeOffset.UtcNow,
                EvidenceHash(context), false);
            await WriteCachedAsync(context, cacheDirectory, result, cancellationToken).ConfigureAwait(false);
            // The atomic cache commit is the completion point. Do not report a
            // completed, committed answer as cancelled after that point.
            return result;
        }
        finally { _analysisGate.Release(); }
    }

    private static (IReadOnlyList<EvidenceAnchor> Anchors, string Caveat) EvidenceAnchors(AssistantContext context)
    {
        var lines = context.DataPrompt.Split('\n').Select(x => x.Trim()).ToArray();
        var heading = Array.FindIndex(lines, line => line.StartsWith("DREI GRÖSSTE ZUSAMMENHÄNGENDE MESSÄNDERUNGEN", StringComparison.Ordinal));
        var anchors = new List<EvidenceAnchor>();
        var caveat = "";
        if (heading >= 0)
        {
            foreach (var line in lines.Skip(heading + 1))
            {
                if (line.StartsWith("Keine deutliche zusammenhängende Änderung", StringComparison.Ordinal))
                {
                    caveat = line + " Das belegt keinen ruhigen Verlauf in unbeobachteten Zeiträumen oder bei zu kurzer Messstrecke.";
                    break;
                }
                if (line.Length == 0) continue;
                if (!Regex.IsMatch(line, @"^\d{2}:\d{2}.*: CO₂ ")) break;
                anchors.Add(new((anchors.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), line, DisplayEvidence(line)));
                if (anchors.Count == 3) break;
            }
        }
        if (anchors.Count == 0)
        {
            const string prefix = "Letzte gültige Minute: ";
            var last = lines.FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal));
            if (last is null)
                throw new InvalidOperationException("Für die Tagesdeutung fehlt ein überprüfter zeitlicher Messbeleg. Bitte die Tagesauswertung aktualisieren.");
            var source = last[prefix.Length..];
            anchors.Add(new("1", source, DisplayEvidence(source)));
            if (caveat.Length == 0)
                caveat = "Es liegt kein belegtes zusammenhängendes Änderungsfenster vor. Ein einzelner Messpunkt belegt keinen ruhigen Verlauf oder eine Tagesphase.";
        }
        return (anchors, caveat);
    }

    private static string DisplayEvidence(string source)
    {
        var separator = source.IndexOf(": CO₂ ", StringComparison.Ordinal);
        if (separator < 0) throw new InvalidOperationException("Der zeitliche Messbeleg hat ein unbekanntes Format.");
        var clauses = source[(separator + 2)..].TrimEnd('.').Split("; ", StringSplitOptions.RemoveEmptyEntries);
        var selected = clauses.Where(x => !x.Contains("STABIL", StringComparison.Ordinal) &&
            !x.Contains(" leicht ", StringComparison.Ordinal)).Take(2).ToList();
        if (selected.Count < 2)
            selected.AddRange(clauses.Where(x => !selected.Contains(x) && !x.Contains("STABIL", StringComparison.Ordinal)).Take(2 - selected.Count));
        if (selected.Count == 0) selected.AddRange(clauses.Take(2));
        return source[..(separator + 2)] + string.Join("; ", selected)
            .Replace("STIEG", "stieg", StringComparison.Ordinal)
            .Replace("SANK", "sank", StringComparison.Ordinal)
            .Replace("STABIL", "stabil", StringComparison.Ordinal) + ".";
    }

    private static string ComposeValidated(string response, IReadOnlyList<EvidenceAnchor> anchors, string caveat)
    {
        const string invalid = "Die lokale KI hat keine sicher zuordenbare Tagesdeutung geliefert. Bitte erneut auswerten; die Messwerte bleiben unverändert.";
        try
        {
            using var document = JsonDocument.Parse(response);
            var root = document.RootElement;
            RequireProperties(root, "overview", "phases", "uncertainty");
            var overview = Narrative(root.GetProperty("overview"), 350);
            var uncertainty = Narrative(root.GetProperty("uncertainty"), 300);
            var phases = root.GetProperty("phases");
            if (phases.ValueKind != JsonValueKind.Array || phases.GetArrayLength() != anchors.Count) throw new FormatException();
            var result = new StringBuilder(overview);
            if (caveat.Length > 0) result.Append("\n\n").Append(caveat);
            var index = 0;
            foreach (var phase in phases.EnumerateArray())
            {
                RequireProperties(phase, "id", "scenario", "alternative");
                var id = phase.GetProperty("id");
                if (id.ValueKind != JsonValueKind.String || id.GetString() != anchors[index].Id)
                    throw new FormatException();
                var scenario = RemovePrefix(Narrative(phase.GetProperty("scenario"), 300), "Möglich:");
                var alternative = RemovePrefix(Narrative(phase.GetProperty("alternative"), 300), "Alternative:");
                result.Append("\n\n").Append(anchors[index++].Display)
                    .Append("\nMöglich: ").Append(scenario).Append(" Alternative: ").Append(alternative);
            }
            return result.Append("\n\n").Append(uncertainty).ToString();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            throw new InvalidOperationException(invalid, exception);
        }
    }

    private static void RequireProperties(JsonElement element, params string[] expected)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new FormatException();
        var names = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (names.Length != expected.Length || names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
            names.Any(name => !expected.Contains(name, StringComparer.Ordinal))) throw new FormatException();
    }

    private static string Narrative(JsonElement element, int maximumLength)
    {
        if (element.ValueKind != JsonValueKind.String) throw new FormatException();
        var text = element.GetString()!.Trim();
        var withoutCo2 = text.Replace("CO₂", "CO", StringComparison.Ordinal);
        if (text.Length == 0 || text.Length > maximumLength || withoutCo2.Any(char.IsNumber) ||
            text.Any(char.IsControl) || ForbiddenNarrative.IsMatch(withoutCo2)) throw new FormatException();
        return text;
    }

    private static string RemovePrefix(string text, string prefix)
    {
        while (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) text = text[prefix.Length..].Trim();
        if (text.Length == 0) throw new FormatException();
        return text;
    }

    private sealed record EvidenceAnchor(string Id, string Source, string Display);

    public async Task<LocalDayInterpretation?> TryReadCachedAsync(AssistantContext context, string cacheDirectory,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        token.ThrowIfCancellationRequested();
        if (!context.HasData) return null;
        var path = CachePath(context, cacheDirectory);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length is 0 or > MaximumCacheBytes) return null;
            var saved = await JsonSerializer.DeserializeAsync<CacheEntry>(stream, cancellationToken: token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (saved is null || saved.PromptVersion != PromptVersion || saved.ModelName != ModelName ||
                saved.EvidenceHash != EvidenceHash(context) || string.IsNullOrWhiteSpace(saved.Text) ||
                saved.CreatedAt == default) return null;
            return new(saved.Text, saved.ModelName, saved.CreatedAt, saved.EvidenceHash, true);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }

    private string EvidenceHash(AssistantContext context) => Hash(JsonSerializer.Serialize(new[]
    {
        PromptVersion, DayInstructions, ModelName, context.ContextKey,
        context.SourceText, context.SystemPrompt, context.DataPrompt
    }));

    // One replaceable slot per source/series/day, regardless of how often that day's
    // evidence changes. Model and prompt versions are verified inside the file.
    // No older files or unrelated user files are pruned or deleted.
    private static string CachePath(AssistantContext context, string cacheDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        return Path.Combine(cacheDirectory, "day-" + Hash(context.ContextKey) + ".json");
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static async Task WriteCachedAsync(AssistantContext context, string cacheDirectory,
        LocalDayInterpretation interpretation, CancellationToken token)
    {
        var path = CachePath(context, cacheDirectory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(cacheDirectory);
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, new CacheEntry(PromptVersion,
                    interpretation.ModelName, interpretation.EvidenceHash, interpretation.Text,
                    interpretation.CreatedAt), cancellationToken: token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        // A complete local answer remains useful if the cache directory is read-only
        // or unavailable. Cancellation still propagates and never commits a partial file.
        catch (IOException) { token.ThrowIfCancellationRequested(); }
        catch (UnauthorizedAccessException) { token.ThrowIfCancellationRequested(); }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed record CacheEntry(string PromptVersion, string ModelName, string EvidenceHash,
        string Text, DateTimeOffset CreatedAt);
}

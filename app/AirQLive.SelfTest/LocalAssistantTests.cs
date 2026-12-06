using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using AirQLive.Core.Assistant;

internal static class LocalAssistantTests
{
    public static async Task Run(Action<bool, string> check)
    {
        var balanced = new LocalAssistantOptions("runtime", "model", "airq-local", threads: 4);
        check(balanced.BatchThreads == Math.Min(8, Environment.ProcessorCount) && balanced.Threads == 4,
            "Prompt-Verarbeitung kann mehr CPU-Threads nutzen als die Textgenerierung");
        var profileRoot = Path.Combine(Path.GetTempPath(), "AirQ Qwen3.5 profile " + Guid.NewGuid().ToString("N"));
        var profile = LocalAiProfile.CreateOptions(profileRoot);
        check(profile.ModelName == "Qwen3.5-4B" &&
              profile.ModelPath == Path.Combine(profileRoot, "models", "Qwen3.5-4B-Q4_K_M.gguf") &&
              profile.RuntimePath == Path.Combine(profileRoot, "runtime", "llama-server.exe") &&
              profile.ContextSize == 8192 && profile.Threads == 4 && profile.BatchThreads <= 8 &&
              !Directory.Exists(profileRoot),
            "Qwen3.5-Profil wählt lokale Laptop-Dateien ohne Download oder Modellstart");

        var key = "test-private-key";
        var start = LocalAssistantService.BuildStartInfo(balanced, key);
        var args = start.ArgumentList.ToArray();
        bool HasArgument(string name, string value) => Array.IndexOf(args, name) is var index &&
            index >= 0 && index + 1 < args.Length && args[index + 1] == value;
        check(!start.UseShellExecute && start.CreateNoWindow &&
              start.RedirectStandardError && start.RedirectStandardOutput &&
              HasArgument("--host", "127.0.0.1") && HasArgument("--api-key", key) &&
              args.Contains("--no-webui") && !args.Contains("--host-all"),
            "Modellprozess bleibt verborgen und ausschließlich auf geschütztem Loopback");
        check(HasArgument("--parallel", "1") && HasArgument("--reasoning", "off") &&
              args.Contains("--cache-prompt") && args.Contains("--jinja") &&
              HasArgument("--ctx-size", "4096"),
            "Laptop startet einen gecachten Modellslot mit deaktiviertem Qwen3.5-Denken");
        var missing = new LocalAssistantOptions("missing-llama-server.exe", "missing-model.gguf", "airq-local");
        using (var service = new LocalAssistantService(missing))
        {
            check(service.ModelName == "airq-local",
                "Assistent meldet den tatsächlich konfigurierten Modellnamen");
            var status = await service.CheckAvailabilityAsync();
            check(!status.IsAvailable && status.Message.Contains("llama-server.exe"),
                "Lokaler Assistent meldet fehlende Laufzeit ohne Modellstart");
        }

        var folder = Path.Combine(Path.GetTempPath(), "AirQLive-AssistantTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var runtime = Path.Combine(folder, "llama-server.exe");
            var model = Path.Combine(folder, "model.gguf");
            File.WriteAllBytes(runtime, [1]);
            File.WriteAllBytes(model, [1, 2, 3, 4]);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            using var service = new LocalAssistantService(new(runtime, model, "airq-local", port: port));
            var corrupt = await service.CheckAvailabilityAsync();
            check(!corrupt.IsAvailable && corrupt.Message.Contains("GGUF"),
                "Lokaler Assistent erkennt eine unvollständige Modelldatei");
            File.WriteAllBytes(model, "GGUF"u8.ToArray());
            var ready = await service.CheckAvailabilityAsync();
            check(ready.IsAvailable && ready.Message.Contains("ersten Frage"),
                "Verfügbarkeit prüft Dateien, startet aber keinen Modellserver");
            var startError = "";
            try
            {
                await service.GenerateAsync("Antworte kurz.", [new AssistantMessage("user", "Test")]);
            }
            catch (InvalidOperationException ex) { startError = ex.Message; }
            check(startError.Contains("llama-server.exe"),
                "Defekte lokale Laufzeit liefert einen verständlichen Startfehler");
        }
        finally
        {
            File.Delete(Path.Combine(folder, "llama-server.exe"));
            File.Delete(Path.Combine(folder, "model.gguf"));
            Directory.Delete(folder);
        }

        var payload = JsonSerializer.Serialize(AssistantProtocol.Request("airq-local", "Nutze nur Messdaten.",
            [new AssistantMessage("user", "Was ist passiert?")]));
        using (var json = JsonDocument.Parse(payload))
        {
            var root = json.RootElement;
            check(root.GetProperty("stream").GetBoolean() && root.GetProperty("max_tokens").GetInt32() == 800 &&
                  !root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean() &&
                  root.GetProperty("reasoning_effort").GetString() == "none" &&
                  root.GetProperty("messages")[0].GetProperty("role").GetString() == "system",
                "Lokale Anfrage streamt begrenzt und deaktiviert Qwen-Denken");
            check(root.GetProperty("temperature").GetDouble() == 0.3 &&
                  root.TryGetProperty("top_p", out var topP) && topP.GetDouble() == 0.8 &&
                  root.TryGetProperty("top_k", out var topK) && topK.GetInt32() == 20 &&
                  root.TryGetProperty("min_p", out var minP) && minP.GetDouble() == 0 &&
                  root.TryGetProperty("presence_penalty", out var presencePenalty) && presencePenalty.GetDouble() == 0 &&
                  root.TryGetProperty("repeat_penalty", out var repeatPenalty) && repeatPenalty.GetDouble() == 1,
                "Messdaten-Anfrage nutzt begrenzte Qwen3.5-Auswahl ohne Neuheitsdruck");
        }

        var chunk = AssistantProtocol.DecodeData("{\"choices\":[{\"delta\":{\"content\":\"Fenster möglich\",\"reasoning_content\":\"intern\"}}]}");
        check(chunk.Kind == AssistantStreamKind.Content && chunk.Text == "Fenster möglich" &&
              AssistantProtocol.DecodeData("[DONE]").Kind == AssistantStreamKind.Done,
            "SSE liest sichtbaren Inhalt und Endmarker");
        check(AssistantProtocol.DecodeData("{kaputt").Kind == AssistantStreamKind.Error &&
              AssistantProtocol.DecodeData("{\"choices\":[{\"delta\":{\"reasoning_content\":\"verborgen\"}}]}").Kind == AssistantStreamKind.Ignore,
            "SSE verwirft ungültige Daten und interne Modellgedanken");
        check(AssistantProtocol.DecodeData("{\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}").Kind == AssistantStreamKind.Error,
            "Eine wegen Tokenlimit abgebrochene Antwort wird nicht als vollständige Auswertung ausgegeben");
        check(AssistantProtocol.VisibleText("<think>intern</think>Die Luft änderte sich.") == "Die Luft änderte sich." &&
              AssistantProtocol.VisibleText("Antwort <think>noch nicht fertig") == "Antwort " &&
              AssistantProtocol.VisibleText("Antwort <thi") == "Antwort ",
            "Gedanken-Tags erscheinen weder während Streaming noch im Endtext");
    }
}

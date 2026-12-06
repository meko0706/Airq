using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

[assembly: InternalsVisibleTo("AirQLive.SelfTest")]

namespace AirQLive.Core.Assistant;

internal enum AssistantStreamKind { Ignore, Content, Done, Error }
internal readonly record struct AssistantStreamItem(AssistantStreamKind Kind, string Text = "");

internal static class AssistantProtocol
{
    internal static object Request(string modelName, string systemPrompt, IReadOnlyList<AssistantMessage> messages)
    {
        var turns = new List<object> { new { role = "system", content = systemPrompt } };
        foreach (var message in messages)
        {
            if (message.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(message.Content))
                throw new ArgumentException("Der Chatverlauf enthält eine ungültige Nachricht.", nameof(messages));
            turns.Add(new { role = message.Role, content = message.Content });
        }
        return new
        {
            model = modelName,
            messages = turns,
            stream = true,
            max_tokens = 800,
            // Keep factual room-data interpretations stable and concise. The
            // vocabulary filters follow the model's non-thinking profile; no
            // novelty penalty should push it to invent another room scenario.
            temperature = 0.3,
            top_p = 0.8,
            top_k = 20,
            min_p = 0.0,
            presence_penalty = 0.0,
            repeat_penalty = 1.0,
            chat_template_kwargs = new { enable_thinking = false },
            reasoning_effort = "none"
        };
    }

    internal static AssistantStreamItem DecodeData(string data)
    {
        if (string.IsNullOrWhiteSpace(data)) return new(AssistantStreamKind.Ignore);
        if (data.Trim().Equals("[DONE]", StringComparison.Ordinal)) return new(AssistantStreamKind.Done);
        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new(AssistantStreamKind.Error, "Der lokale Modellserver hat eine ungültige Antwort gesendet.");
            if (root.TryGetProperty("error", out var error))
            {
                var message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var detail)
                    ? detail.GetString() : error.ToString();
                return new(AssistantStreamKind.Error, message ?? "Unbekannter Modellfehler");
            }
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                return new(AssistantStreamKind.Ignore);
            var choice = choices[0];
            if (choice.ValueKind == JsonValueKind.Object && choice.TryGetProperty("finish_reason", out var finishReason) &&
                finishReason.ValueKind == JsonValueKind.String && finishReason.GetString() == "length")
                return new(AssistantStreamKind.Error,
                    "Die Antwort hat die lokale Längenbegrenzung erreicht und ist unvollständig. Bitte die Frage enger eingrenzen.");
            if (choice.ValueKind != JsonValueKind.Object || !choice.TryGetProperty("delta", out var delta) ||
                delta.ValueKind != JsonValueKind.Object || !delta.TryGetProperty("content", out var content))
                return new(AssistantStreamKind.Ignore);
            if (content.ValueKind == JsonValueKind.String)
                return new(AssistantStreamKind.Content, content.GetString() ?? "");
            if (content.ValueKind == JsonValueKind.Array)
            {
                var text = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                    if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                        text.Append(value.GetString());
                return new(AssistantStreamKind.Content, text.ToString());
            }
            return new(AssistantStreamKind.Ignore);
        }
        catch (JsonException)
        {
            return new(AssistantStreamKind.Error, "Der lokale Modellserver hat eine ungültige Antwort gesendet.");
        }
    }

    // Some models may still include thought tags despite the request option.
    // Keep them out of both streamed UI updates and the final answer.
    internal static string VisibleText(string raw)
    {
        var visible = new StringBuilder(raw.Length);
        var position = 0;
        while (position < raw.Length)
        {
            var start = raw.IndexOf("<think>", position, StringComparison.OrdinalIgnoreCase);
            if (start < 0) { visible.Append(raw, position, raw.Length - position); break; }
            visible.Append(raw, position, start - position);
            var end = raw.IndexOf("</think>", start + 7, StringComparison.OrdinalIgnoreCase);
            if (end < 0) break;
            position = end + 8;
        }
        var result = visible.ToString();
        // A streaming chunk can end halfway through "<think>". Do not send
        // that fragment to the UI while waiting for the rest of the tag.
        const string openingTag = "<think>";
        for (var length = Math.Min(openingTag.Length - 1, result.Length); length > 0; length--)
            if (result.EndsWith(openingTag[..length], StringComparison.OrdinalIgnoreCase))
                return result[..^length];
        return result;
    }
}

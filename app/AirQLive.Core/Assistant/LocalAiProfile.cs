namespace AirQLive.Core.Assistant;

/// <summary>The text-only model profile installed with AirQ on this laptop.</summary>
public static class LocalAiProfile
{
    public const string ModelName = "Qwen3.5-4B";
    public const string ModelFileName = "Qwen3.5-4B-Q4_K_M.gguf";

    public static LocalAssistantOptions CreateOptions(string kiRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kiRoot);
        return new LocalAssistantOptions(
            Path.Combine(kiRoot, "runtime", "llama-server.exe"),
            Path.Combine(kiRoot, "models", ModelFileName), ModelName,
            threads: 4, contextSize: 8192, idleMinutes: 5);
    }
}

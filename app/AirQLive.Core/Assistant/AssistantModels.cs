namespace AirQLive.Core.Assistant;

public sealed class LocalAssistantOptions
{
    public LocalAssistantOptions(string runtimePath, string modelPath, string modelName,
        int port = 47831, int threads = 4, int contextSize = 4096, int idleMinutes = 5, int batchThreads = 0)
    {
        RuntimePath = runtimePath;
        ModelPath = modelPath;
        ModelName = modelName;
        Port = port;
        Threads = threads;
        ContextSize = contextSize;
        IdleMinutes = idleMinutes;
        BatchThreads = batchThreads > 0 ? batchThreads : Math.Min(threads * 2, Environment.ProcessorCount);
    }

    public string RuntimePath { get; }
    public string ModelPath { get; }
    public string ModelName { get; }
    public int Port { get; }
    public int Threads { get; }
    public int ContextSize { get; }
    public int IdleMinutes { get; }
    public int BatchThreads { get; }
}

public sealed record AssistantMessage(string Role, string Content);

public sealed record AssistantAvailability(bool IsAvailable, string Message);

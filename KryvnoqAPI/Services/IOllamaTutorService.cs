using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services;

// The streaming contract lets the UI display generated text progressively and cancel a slow local model request.
public interface IOllamaTutorService
{
    // Vulnerability context is optional; the service implementation is responsible for treating scanner text as untrusted.
    IAsyncEnumerable<string> StreamResponseAsync(
        string message,
        IReadOnlyList<ChatTurn> history,
        Vulnerability? vulnerability,
        CancellationToken cancellationToken = default);

    Task<TrainingCatalogSeedData> GenerateTrainingModuleAsync(
        string topic,
        Vulnerability? vulnerability,
        IReadOnlyList<string> existingTitles,
        string? difficulty = null,
        CancellationToken cancellationToken = default);
}

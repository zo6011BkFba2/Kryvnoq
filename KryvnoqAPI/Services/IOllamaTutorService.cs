using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services;

public interface IOllamaTutorService
{
    IAsyncEnumerable<string> StreamResponseAsync(
        string message,
        IReadOnlyList<ChatTurn> history,
        Vulnerability? vulnerability,
        CancellationToken cancellationToken = default);
}

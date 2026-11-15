using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services
{
    // Keep scan acceptance and import semantics behind one interface so upload and preview routes cannot diverge.
    public interface INessusParser
    {
        // Validate the extension before copying or parsing a potentially large upload.
        bool IsSupportedFile(string fileName);

        // Preview uses the same parser and dedup rules as import, but performs no writes.
        Task<ScanImportResult> PreviewAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);

        // Persistence must remain all-or-nothing even though parsing saves bounded batches.
        Task<ScanImportResult> ParseAndSaveAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);
    }
}

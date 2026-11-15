using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services
{
    public interface INessusParser
    {
        /// <summary>
        /// Returns true if the filename looks like a supported Nessus scan file (.nessus, .xml, or .csv)
        /// </summary>
        bool IsSupportedFile(string fileName);

        /// <summary>
        /// Preview or persist a Nessus XML or CSV import.
        /// </summary>
        Task<ScanImportResult> PreviewAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);
        Task<ScanImportResult> ParseAndSaveAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);
    }
}

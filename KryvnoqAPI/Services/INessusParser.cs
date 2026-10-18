using System.IO;
using System.Threading.Tasks;

namespace KryvnoqAPI.Services
{
    public interface INessusParser
    {
        /// <summary>
        /// Returns true if the filename looks like a supported Nessus scan file (.nessus or .xml)
        /// </summary>
        bool IsSupportedFile(string fileName);

        /// <summary>
        /// Parse the provided stream (Nessus XML) and persist vulnerabilities to the database.
        /// Returns the number of vulnerabilities saved.
        /// </summary>
        Task<int> ParseAndSaveAsync(Stream fileStream, string fileName);
    }
}

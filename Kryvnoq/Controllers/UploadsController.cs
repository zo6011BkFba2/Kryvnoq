using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Kryvnoq.Services;

namespace Kryvnoq.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UploadsController : ControllerBase
    {
        private readonly INessusParser _parser;
        private readonly ILogger<UploadsController> _logger;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;

        public UploadsController(INessusParser parser, ILogger<UploadsController> logger, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env)
        {
            _parser = parser;
            _logger = logger;
            _env = env;
        }

        /// <summary>
        /// Accept a multipart file upload containing a Nessus scan (.nessus or .xml).
        /// Returns the number of vulnerabilities persisted.
        /// </summary>
        [HttpPost("scan")]
        [RequestSizeLimit(50 * 1024 * 1024)] // 50 MB limit
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UploadScan([FromForm] IFormFile file)
        {
            if (file == null)
            {
                return BadRequest(new { error = "No file provided" });
            }

            if (!_parser.IsSupportedFile(file.FileName))
            {
                return BadRequest(new { error = "Unsupported file extension. Allowed: .nessus, .xml" });
            }

            // Save to temp file to ensure reliable, seekable stream for parser.
            var tempPath = string.Empty;
            try
            {
                var ext = System.IO.Path.GetExtension(file.FileName)?.ToLowerInvariant() ?? string.Empty;
                tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ext);

                await using (var fs = System.IO.File.Create(tempPath))
                {
                    await file.CopyToAsync(fs);
                }

                await using var readStream = System.IO.File.OpenRead(tempPath);
                var count = await _parser.ParseAndSaveAsync(readStream, file.FileName);
                return Ok(new { imported = count });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process uploaded scan file {FileName}", file.FileName);
                if (_env.IsDevelopment())
                {
                    // Return detailed error in Development to aid debugging
                    return StatusCode(500, new { error = "Failed to process file", detail = ex.ToString() });
                }
                return StatusCode(500, new { error = "Failed to process file" });
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(tempPath) && System.IO.File.Exists(tempPath))
                        System.IO.File.Delete(tempPath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete temporary upload file {TempPath}", tempPath);
                }
            }
        }
    }
}

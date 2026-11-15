using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using KryvnoqAPI.Services;

namespace KryvnoqAPI.Controllers
{
    // Centralize upload validation and temporary-file handling before passing a stream to the parser service.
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

        // Saving is atomic in the parser even though uploads are copied to disk to avoid buffering large scans in memory.
        [HttpPost("scan")]
        [RequestSizeLimit(50 * 1024 * 1024)] // 50 MB limit
        public Task<IActionResult> UploadScan([FromForm] IFormFile? file, CancellationToken cancellationToken) =>
            ProcessUploadAsync(file, preview: false, cancellationToken);

        // Preview goes through the same parser but does not write; the confirmation action later performs the real import.
        [HttpPost("preview")]
        [RequestSizeLimit(50 * 1024 * 1024)]
        public Task<IActionResult> PreviewScan([FromForm] IFormFile? file, CancellationToken cancellationToken) =>
            ProcessUploadAsync(file, preview: true, cancellationToken);

        private async Task<IActionResult> ProcessUploadAsync(IFormFile? file, bool preview, CancellationToken cancellationToken)
        {
            if (file == null)
            {
                return BadRequest(new { error = "No file provided" });
            }

            if (file.Length == 0)
                return BadRequest(new { error = "The selected file is empty." });

            if (!_parser.IsSupportedFile(file.FileName))
            {
                return BadRequest(new { error = "Unsupported file extension. Allowed: .nessus, .xml, .csv" });
            }

            var tempPath = string.Empty;
            try
            {
                var ext = System.IO.Path.GetExtension(file.FileName)?.ToLowerInvariant() ?? string.Empty;
                tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ext);

                await using (var fs = System.IO.File.Create(tempPath))
                {
                    await file.CopyToAsync(fs, cancellationToken);
                }

                await using var readStream = System.IO.File.OpenRead(tempPath);
                var result = preview
                    ? await _parser.PreviewAsync(readStream, file.FileName, cancellationToken)
                    : await _parser.ParseAndSaveAsync(readStream, file.FileName, cancellationToken);
                return Ok(result);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or
                                       Microsoft.VisualBasic.FileIO.MalformedLineException or ArgumentException)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process uploaded scan file {FileName}", file.FileName);
                if (_env.IsDevelopment())
                {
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

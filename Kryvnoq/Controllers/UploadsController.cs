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

        public UploadsController(INessusParser parser, ILogger<UploadsController> logger)
        {
            _parser = parser;
            _logger = logger;
        }

        /// <summary>
        /// Accept a multipart file upload containing a Nessus scan (.nessus or .xml).
        /// Returns the number of vulnerabilities persisted.
        /// </summary>
        [HttpPost("scan")]
        [RequestSizeLimit(50 * 1024 * 1024)] // 50 MB limit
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

            try
            {
                using var stream = file.OpenReadStream();
                var count = await _parser.ParseAndSaveAsync(stream, file.FileName);
                return Ok(new { imported = count });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process uploaded scan file");
                return StatusCode(500, new { error = "Failed to process file" });
            }
        }
    }
}

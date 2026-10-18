using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Kryvnoq.Data;
using Kryvnoq.Services;

namespace Kryvnoq.Pages
{
    public class UploadModel : PageModel
    {
        private readonly INessusParser _parser;
        private readonly ILogger<UploadModel> _logger;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;
        private readonly AppDbContext _db;

        public UploadModel(INessusParser parser, ILogger<UploadModel> logger, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env, AppDbContext db)
        {
            _parser = parser;
            _logger = logger;
            _env = env;
            _db = db;
        }

        [BindProperty]
        public IFormFile? UploadFile { get; set; }

        public string? Message { get; set; }

        public void OnGet()
        {
            IsDevelopment = _env.IsDevelopment();
        }

        public bool IsDevelopment { get; set; }

        public async Task<IActionResult> OnPostResetAsync()
        {
            if (!_env.IsDevelopment())
            {
                Message = "Database reset is allowed only in Development environment.";
                return Page();
            }

            try
            {
                await _db.Database.EnsureDeletedAsync();
                await _db.Database.EnsureCreatedAsync();
                Message = "Database reset: schema recreated.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database reset failed");
                Message = "Failed to reset database: " + ex.Message;
            }

            return Page();
        }

        [RequestFormLimits(MultipartBodyLengthLimit = 50 * 1024 * 1024)]
        [RequestSizeLimit(50 * 1024 * 1024)]
        public async Task<IActionResult> OnPostAsync()
        {
            if (UploadFile == null)
            {
                Message = "No file selected.";
                return Page();
            }

            if (!_parser.IsSupportedFile(UploadFile.FileName))
            {
                Message = "Unsupported file type. Use .nessus or .xml";
                return Page();
            }

            // Save to a temporary file first to ensure a stable, seekable stream and
            // to avoid holding non-seekable network streams during parsing.
            var tempPath = string.Empty;
            try
            {
                var ext = System.IO.Path.GetExtension(UploadFile.FileName)?.ToLowerInvariant() ?? string.Empty;
                tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ext);

                await using (var fs = System.IO.File.Create(tempPath))
                {
                    await UploadFile.CopyToAsync(fs);
                }

                await using var readStream = System.IO.File.OpenRead(tempPath);
                var count = await _parser.ParseAndSaveAsync(readStream, UploadFile.FileName);
                Message = $"Imported {count} vulnerabilities.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Upload failed processing file {FileName}", UploadFile?.FileName);
                if (_env.IsDevelopment())
                {
                    Message = "Failed to process the uploaded file: " + ex.ToString();
                }
                else
                {
                    Message = "Failed to process the uploaded file. See logs for details.";
                }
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

            return Page();
        }
    }
}

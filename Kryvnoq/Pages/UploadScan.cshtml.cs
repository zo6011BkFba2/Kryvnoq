using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Kryvnoq.Services;

namespace Kryvnoq.Pages
{
    public class UploadScanModel : PageModel
    {
        private readonly INessusParser _parser;
        private readonly ILogger<UploadScanModel> _logger;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;

        public UploadScanModel(INessusParser parser, ILogger<UploadScanModel> logger, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env)
        {
            _parser = parser;
            _logger = logger;
            _env = env;
        }

        [BindProperty]
        public IFormFile? File { get; set; }

        public string? ResultMessage { get; set; }

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (File == null)
            {
                ResultMessage = "No file selected.";
                return Page();
            }

            if (!_parser.IsSupportedFile(File.FileName))
            {
                ResultMessage = "Unsupported file type. Use .nessus or .xml";
                return Page();
            }

            try
            {
                using var stream = File.OpenReadStream();
                var count = await _parser.ParseAndSaveAsync(stream, File.FileName);
                ResultMessage = $"Imported {count} vulnerabilities.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Upload failed");
                if (_env.IsDevelopment())
                {
                    ResultMessage = "Failed to process the uploaded file: " + ex.ToString();
                }
                else
                {
                    ResultMessage = "Failed to process the uploaded file.";
                }
            }

            return Page();
        }
    }
}

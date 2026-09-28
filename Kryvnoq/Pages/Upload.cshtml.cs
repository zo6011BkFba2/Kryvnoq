using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Kryvnoq.Services;

namespace Kryvnoq.Pages
{
    public class UploadModel : PageModel
    {
        private readonly INessusParser _parser;
        private readonly ILogger<UploadModel> _logger;

        public UploadModel(INessusParser parser, ILogger<UploadModel> logger)
        {
            _parser = parser;
            _logger = logger;
        }

        [BindProperty]
        public IFormFile? UploadFile { get; set; }

        public string? Message { get; set; }

        public void OnGet()
        {
        }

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

            try
            {
                using var stream = UploadFile.OpenReadStream();
                var count = await _parser.ParseAndSaveAsync(stream, UploadFile.FileName);
                Message = $"Imported {count} vulnerabilities.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Upload failed");
                Message = "Failed to process the uploaded file.";
            }

            return Page();
        }
    }
}

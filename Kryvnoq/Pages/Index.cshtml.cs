using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kryvnoq.Pages
{
    public class IndexModel : PageModel
    {
        public IActionResult OnGet()
        {
            // Redirect root to the Dashboard as the application's landing page
            return RedirectToPage("/Dashboard");
        }
    }
}

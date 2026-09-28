using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Kryvnoq.Data;
using Kryvnoq.Models;

namespace Kryvnoq.Pages
{
    public class DashboardModel : PageModel
    {
        private readonly AppDbContext _db;

        public DashboardModel(AppDbContext db)
        {
            _db = db;
        }

        public List<Vulnerability> Vulnerabilities { get; set; } = new List<Vulnerability>();

        public async Task OnGetAsync()
        {
            // Load latest vulnerabilities; limit to 200 for performance
            Vulnerabilities = await _db.Vulnerabilities
                .AsNoTracking()
                .OrderByDescending(v => v.ID)
                .Take(200)
                .ToListAsync();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CapstoneFrontend.Models;

namespace CapstoneFrontend.ViewModels
{
    public class InfomationPageViewModel : ViewModelBase
    {
        private static readonly List<OWASPItem> _owasp = new()
        {
            new("A01:2025", "Broken Access Control"),
            new("A02:2025", "Security Misconfiguration"),
            new("A03:2025", "Software Supply Chain Failures"),
            new("A04:2025", "Cryptographic Failures"),
            new("A05:2025", "Injection"),
            new("A06:2025", "Insecure Design"),
            new("A07:2025", "Authentication Failures"),
            new("A08:2025", "Software or Data Integrity Failures"),
            new("A09:2025", "Security Logging and Alerting Failures"),
            new("A10:2025", "Mishandling of Exceptional Conditions"),
        };

        public List<OWASPItem> OWASPTopTen => _owasp;
    }
}

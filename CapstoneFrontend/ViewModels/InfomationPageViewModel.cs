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
            new("A01", "Broken Access Control"),
            new("A02", "Security Misconfiguration"),
            new("A03", "Software Supply Chain Failures"),
            new("A04", "Cryptographic Failures"),
            new("A05", "Injection"),
            new("A06", "Insecure Design"),
            new("A07", "Authentication Failures"),
            new("A08", "Software or Data Integrity Failures"),
            new("A09", "Security Logging and Alerting Failures"),
            new("A10", "Mishandling of Exceptional Conditions"),
        };

        // Left column = 1 to 5, right column = 6 to 10
        public List<OWASPItem> OWASPLeft { get; } = _owasp.Take(5).ToList();
        public List<OWASPItem> OWASPRight { get; } = _owasp.Skip(5).ToList();
    }
}

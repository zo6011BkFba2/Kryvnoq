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
            new("A01", "Broken Access Control", "Users can access data or actions beyond the permissions assigned to them."),
            new("A02", "Security Misconfiguration", "Unsafe defaults, incomplete settings, or unnecessary features can expose an application."),
            new("A03", "Software Supply Chain Failures", "Risks can enter through dependencies, build systems, or software update processes."),
            new("A04", "Cryptographic Failures", "Weak encryption or poor key handling can expose sensitive information."),
            new("A05", "Injection", "Untrusted input is interpreted as part of a command or query."),
            new("A06", "Insecure Design", "Security requirements and likely misuse cases were not adequately addressed during design."),
            new("A07", "Authentication Failures", "Weak identity checks or session handling can let someone act as another user."),
            new("A08", "Software or Data Integrity Failures", "Software or data is accepted without adequate checks of its source or integrity."),
            new("A09", "Security Logging and Alerting Failures", "Missing or insufficient logs and alerts can delay detection and response."),
            new("A10", "Mishandling of Exceptional Conditions", "Errors or unusual states are handled unsafely and may expose information or disrupt service."),
        };

        // Left column = 1 to 5, right column = 6 to 10
        public List<OWASPItem> OWASPLeft { get; } = _owasp.Take(5).ToList();
        public List<OWASPItem> OWASPRight { get; } = _owasp.Skip(5).ToList();
    }
}

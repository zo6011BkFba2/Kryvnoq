using CapstoneFrontend.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CapstoneFrontend.ViewModels
{
    public class InfomationPageViewModel : ViewModelBase
    {
        private static readonly List<OWASPItem> _owasp = new()
        {
            new("A01:2025", "Broken Access Control", "Restrictions on what authenticated users are allowed to do are missing or incorrectly enforced, allowing unauthorized access to data or actions."),
            new("A02:2025", "Security Misconfiguration", "Insecure defaults, incomplete configurations, unnecessary features, or poorly configured cloud and application settings expose the system to attack."),
            new("A03:2025", "Software Supply Chain Failures", "Weaknesses in dependencies, build and deployment processes, or software distribution can introduce compromised or vulnerable components."),
            new("A04:2025", "Cryptographic Failures", "Sensitive data is exposed when encryption is absent or incorrectly implemented, or when keys and other cryptographic protections are poorly managed."),
            new("A05:2025", "Injection", "Untrusted input is interpreted as commands or queries, allowing attackers to alter application behavior or access data."),
            new("A06:2025", "Insecure Design", "Security risks are not adequately addressed during requirements and design, leaving fundamental weaknesses that implementation fixes alone may not resolve."),
            new("A07:2025", "Authentication Failures", "Weak identity verification or session handling can let attackers impersonate users or take over accounts."),
            new("A08:2025", "Software or Data Integrity Failures", "The application trusts software updates, critical data, or serialized content without verifying its integrity and origin."),
            new("A09:2025", "Security Logging and Alerting Failures", "Insufficient logging, monitoring, or alerting makes attacks difficult to detect, investigate, and respond to in time."),
            new("A10:2025", "Mishandling of Exceptional Conditions", "Unexpected errors and unusual conditions are not handled safely, potentially causing insecure behavior, information disclosure, or service disruption."),
        };

        private static readonly string NotesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Kryvnoq", "notes.txt");

        private string _notes = LoadNotes();

        public List<OWASPItem> OWASPTopTen => _owasp;
        public List<OWASPItem> OWASPGridOrder =>
            Enumerable.Range(0, 5)
                .SelectMany(i => new[] { _owasp[i], _owasp[i + 5] })
                .ToList();

        public string Notes
        {
            get => _notes;
            set
            {
                if (SetProperty(ref _notes, value))
                    SaveNotes(value);
            }
        }

        private static string LoadNotes()
        {
            try { return File.Exists(NotesPath) ? File.ReadAllText(NotesPath) : string.Empty; }
            catch { return string.Empty; }
        }

        private static void SaveNotes(string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(NotesPath)!);
                File.WriteAllText(NotesPath, text ?? string.Empty);
            }
            catch { /* ignore save errors so typing never crashes the app */ }
        }
    }
}

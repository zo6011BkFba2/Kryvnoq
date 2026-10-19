using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Avalonia;

namespace CapstoneFrontend.Models
{
    public record Ticket(string Id, string Title, string Priority, string Status, string Host, string? Mitigation, Thickness RowPadding);
}

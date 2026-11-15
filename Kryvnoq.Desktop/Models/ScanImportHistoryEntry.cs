using System;

namespace Kryvnoq.Desktop.Models;

public sealed record ScanImportHistoryEntry(string FileName, DateTimeOffset ImportedAt, int ImportedRows, int DuplicateRows, int SkippedRows);

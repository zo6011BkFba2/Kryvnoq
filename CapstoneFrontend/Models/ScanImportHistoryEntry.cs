using System;

namespace CapstoneFrontend.Models;

public sealed record ScanImportHistoryEntry(string FileName, DateTimeOffset ImportedAt, int ImportedRows, int DuplicateRows, int SkippedRows);

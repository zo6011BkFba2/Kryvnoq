namespace KryvnoqAPI.Models;

public sealed record ScanImportResult(int ParsedRows, int ImportedRows, int DuplicateRows, int SkippedRows);

using System.Text;

namespace KryvnoqAPI.Services;

// Tutorial and exercise imports need quoted fields to preserve commas and newlines in instructional content.
public static class CsvRecordParser
{
    // A small state machine keeps malformed input errors actionable without silently shifting later columns.
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string csv)
    {
        var records = new List<IReadOnlyList<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var afterQuote = false;
        var line = 1;

        // afterQuote distinguishes legal trailing whitespace/separators from junk that would corrupt the row shape.
        for (var index = 0; index < csv.Length; index++)
        {
            var character = csv[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < csv.Length && csv[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                        afterQuote = true;
                    }
                }
                else
                {
                    field.Append(character);
                    if (character == '\n')
                        line++;
                }
                continue;
            }

            if (afterQuote && character is not (',' or '\r' or '\n' or ' ' or '\t'))
                throw new FormatException($"Unexpected character after a quoted CSV field on line {line}.");

            if (character == '"')
            {
                if (field.Length != 0 || afterQuote)
                    throw new FormatException($"Unexpected quote in an unquoted CSV field on line {line}.");
                quoted = true;
            }
            else if (character == ',')
            {
                fields.Add(field.ToString().Trim());
                field.Clear();
                afterQuote = false;
            }
            else if (character is '\r' or '\n')
            {
                fields.Add(field.ToString().Trim());
                field.Clear();
                AddRecord(records, fields);
                fields = [];
                afterQuote = false;
                if (character == '\r' && index + 1 < csv.Length && csv[index + 1] == '\n')
                    index++;
                line++;
            }
            else if (!afterQuote || character is not (' ' or '\t'))
            {
                field.Append(character);
            }
        }

        if (quoted)
            throw new FormatException($"CSV has an unclosed quoted field near line {line}.");

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString().Trim());
            AddRecord(records, fields);
        }

        return records;
    }

    private static void AddRecord(List<IReadOnlyList<string>> records, List<string> fields)
    {
        if (fields.Any(field => !string.IsNullOrWhiteSpace(field)))
            records.Add(fields.ToArray());
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CapstoneFrontend.Models;

namespace CapstoneFrontend.Services;

public sealed class ApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;

    public static ApiClient CreateDefault()
    {
        var baseAddress = Environment.GetEnvironmentVariable("KRYVNOQ_API_URL") ?? "http://localhost:5102/";
        return new ApiClient(new HttpClient { BaseAddress = new Uri(baseAddress, UriKind.Absolute) });
    }

    private sealed class ClearDataResult
    {
        public int Deleted { get; set; }
    }

    public ApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<DashboardSummary> GetDashboardSummaryAsync(
        int page = 1,
        int pageSize = 50,
        string search = "",
        string severity = "All",
        string status = "Active",
        string sort = "newest",
        CancellationToken cancellationToken = default)
    {
        var uri = $"api/dashboard/summary?page={page}&pageSize={pageSize}" +
                  $"&search={Uri.EscapeDataString(search)}&severity={Uri.EscapeDataString(severity)}" +
                  $"&status={Uri.EscapeDataString(status)}&sort={Uri.EscapeDataString(sort)}";
        using var response = await _httpClient.GetAsync(uri, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<DashboardSummary>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty dashboard response.");
    }

    public async Task UpdateVulnerabilityStatusAsync(
        int id,
        string status,
        string? triageNote,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PutAsJsonAsync(
            $"api/vulnerabilities/{id}/status",
            new { Status = status, TriageNote = triageNote },
            JsonOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<TutorialSearchResult> GetTutorialsAsync(
        string search = "",
        string tag = "",
        string cve = "",
        string severity = "",
        CancellationToken cancellationToken = default)
    {
        var uri = $"api/tutorials?search={Uri.EscapeDataString(search)}&tag={Uri.EscapeDataString(tag)}" +
                  $"&cve={Uri.EscapeDataString(cve)}&severity={Uri.EscapeDataString(severity)}";
        using var response = await _httpClient.GetAsync(uri, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<TutorialSearchResult>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty tutorial response.");
    }

    public async Task CreateTutorialAsync(TutorialContentRequest tutorial, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/tutorials", tutorial, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<int> ImportTutorialsAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadContentFileAsync("api/tutorials/import", filePath, cancellationToken);

    public async Task DeleteTutorialAsync(int id, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync($"api/tutorials/{id}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<byte[]> DownloadTutorialImportTemplateAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/tutorials/import-template", cancellationToken);

    public async Task<List<ExerciseDefinition>> GetExercisesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("api/exercises", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ExerciseDefinition>>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty exercise list.");
    }

    public async Task CreateExerciseAsync(ExerciseDefinition exercise, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/exercises", exercise, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<int> ImportExercisesAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadContentFileAsync("api/exercises/import", filePath, cancellationToken);

    public async Task DeleteExerciseAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync($"api/exercises/{Uri.EscapeDataString(id)}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<byte[]> DownloadExerciseImportTemplateAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/exercises/import-template", cancellationToken);

    public async IAsyncEnumerable<string> StreamChatAsync(
        IReadOnlyList<ChatTurn> history,
        string message,
        int? vulnerabilityId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/dashboard/chat")
        {
            Content = JsonContent.Create(new ChatRequest
            {
                History = history,
                Message = message,
                VulnerabilityId = vulnerabilityId
            }, options: JsonOptions)
        };
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var eventType = "message";
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventType = line[7..];
                continue;
            }

            if (!line.StartsWith("data: ", StringComparison.Ordinal))
                continue;

            var content = JsonSerializer.Deserialize<string>(line[6..], JsonOptions) ?? string.Empty;
            if (eventType == "error")
                throw new HttpRequestException(content);

            yield return content;
            eventType = "message";
        }
    }

    public Task<ScanImportSummary> PreviewScanAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadScanFileAsync("api/uploads/preview", filePath, cancellationToken);

    public Task<ScanImportSummary> UploadScanAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadScanFileAsync("api/uploads/scan", filePath, cancellationToken);

    public Task<byte[]> ExportVulnerabilitiesAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/data/export", cancellationToken);

    public Task<byte[]> DownloadDatabaseBackupAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/data/backup", cancellationToken);

    public async Task<int> ClearVulnerabilitiesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync("api/data/vulnerabilities", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ClearDataResult>(JsonOptions, cancellationToken);
        return result?.Deleted ?? throw new InvalidOperationException("The API returned an empty clear-data response.");
    }

    private async Task<ScanImportSummary> UploadScanFileAsync(
        string endpoint,
        string filePath,
        CancellationToken cancellationToken)
    {
        await using var fileStream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, "file", Path.GetFileName(filePath));

        using var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<ScanImportSummary>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty scan result.");
    }

    private async Task<byte[]> DownloadFileAsync(string endpoint, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(endpoint, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private async Task<int> UploadContentFileAsync(
        string endpoint,
        string filePath,
        CancellationToken cancellationToken)
    {
        await using var fileStream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, "file", Path.GetFileName(filePath));

        using var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ContentImportResult>(JsonOptions, cancellationToken);
        return result?.Imported ?? throw new InvalidOperationException("The API returned an empty content import result.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var message = "";
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                var error = ReadErrorValue(document.RootElement, "error");
                var detail = ReadErrorValue(document.RootElement, "detail");
                message = string.IsNullOrWhiteSpace(detail) || string.Equals(error, detail, StringComparison.Ordinal)
                    ? error
                    : string.IsNullOrWhiteSpace(error) ? detail : $"{error}: {detail}";
            }
        }
        catch (JsonException)
        {
            // Some infrastructure errors return plain text rather than the API's JSON error shape.
        }

        if (string.IsNullOrWhiteSpace(message))
            message = body.Trim();
        if (message.Length > 4096)
            message = message[..4096];
        if (string.IsNullOrWhiteSpace(message))
            message = response.ReasonPhrase ?? "The API request failed.";

        throw new HttpRequestException(
            $"API request failed ({(int)response.StatusCode}): {message}",
            inner: null,
            statusCode: response.StatusCode);
    }

    private static string? ReadErrorValue(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            _ => value.ToString()
        };
    }

    public sealed class DashboardSummary
    {
        public List<VulnerabilityDto> Vulnerabilities { get; set; } = [];
        public SeverityCounts Counts { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int FilteredCount { get; set; }
    }

    public sealed class VulnerabilityDto
    {
        public int Id { get; set; }
        public string? PluginId { get; set; }
        public string? PluginName { get; set; }
        public string? Cve { get; set; }
        public string? Host { get; set; }
        public string? Severity { get; set; }
        public string? Status { get; set; }
        public string? Description { get; set; }
        public string? Evidence { get; set; }
        public string? Remediation { get; set; }
        public string? TriageNote { get; set; }
    }

    public sealed class TutorialDto
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? StepByStepInstructions { get; set; }
        public string? RelationalTags { get; set; }
        public string MatchType { get; set; } = "General OWASP Reference";
        public string MatchReason { get; set; } = "Included as general OWASP learning material.";
    }

    public sealed class TutorialSearchResult
    {
        public List<TutorialDto> Tutorials { get; set; } = [];
        public string? MatchNotice { get; set; }
    }

    public sealed class TutorialContentRequest
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string StepByStepInstructions { get; set; } = "";
        public string RelationalTags { get; set; } = "";
    }

    private sealed class ContentImportResult
    {
        public int Imported { get; set; }
    }

    public sealed class SeverityCounts
    {
        [JsonPropertyName("severe")]
        public int Severe { get; set; }
        public int High { get; set; }
        public int Medium { get; set; }
        public int Low { get; set; }
        public int Info { get; set; }
        public int Unknown { get; set; }
        public int Total { get; set; }
    }

    public sealed class ScanImportSummary
    {
        public int ParsedRows { get; set; }
        public int ImportedRows { get; set; }
        public int DuplicateRows { get; set; }
        public int SkippedRows { get; set; }
    }

    public sealed class ChatTurn
    {
        public string Role { get; set; } = "";
        public string Content { get; set; } = "";
    }

    private sealed class ChatRequest
    {
        public IReadOnlyList<ChatTurn> History { get; set; } = [];
        public string Message { get; set; } = "";
        public int? VulnerabilityId { get; set; }
    }
}

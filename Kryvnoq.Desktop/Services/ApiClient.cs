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
using Kryvnoq.Desktop.Models;

namespace Kryvnoq.Desktop.Services;

// Centralize URLs, JSON contracts, and error extraction here so view models never interpret raw HTTP responses.
public sealed class ApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;

    // A single configurable base URL lets the desktop target a local or separately hosted API without changing code.
    public static ApiClient CreateDefault()
    {
        var baseAddress = Environment.GetEnvironmentVariable("KRYVNOQ_API_URL") ?? "http://localhost:5102/";
        return new ApiClient(new HttpClient
        {
            BaseAddress = new Uri(baseAddress, UriKind.Absolute),
            Timeout = TimeSpan.FromMinutes(5)
        });
    }

    private sealed class ClearDataResult
    {
        public int Deleted { get; set; }
    }

    private sealed class ClearTrainingModulesResult
    {
        public int DeletedExercises { get; set; }
        public int DeletedTutorials { get; set; }
    }

    // Accept HttpClient injection so request behavior can be tested without starting the API process.
    public ApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    // Search/filter values are escaped independently because they may contain spaces or punctuation from scan data.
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

    // Keep status and note in one request so the analyst's disposition is never saved without its rationale (or vice versa).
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

    public async Task UpdateVulnerabilityStatusesAsync(
        IReadOnlyList<int> ids,
        string status,
        string? triageNote,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PutAsJsonAsync(
            "api/vulnerabilities/bulk-status",
            new { VulnerabilityIds = ids, Status = status, TriageNote = triageNote },
            JsonOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // MatchNotice and per-item reasons let the UI disclose general fallback instead of implying a direct CVE match.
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

    // Authoring requests use the same typed payload as the import schema, keeping manual and bulk creation aligned.
    public async Task<int> CreateTutorialAsync(TutorialContentRequest tutorial, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/tutorials", tutorial, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var created = await response.Content.ReadFromJsonAsync<TutorialDto>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty created tutorial.");
        return created.Id;
    }

    public async Task UpdateTutorialAsync(int id, TutorialContentRequest tutorial, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PutAsJsonAsync($"api/tutorials/{id}", tutorial, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // File uploads are shared with the exercise importer for consistent multipart and error handling.
    public Task<int> ImportTutorialsAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadContentFileAsync("api/tutorials/import", filePath, cancellationToken);

    // The API owns tutorial content; deleting it here prevents client-only removal that would reappear after reload.
    public async Task DeleteTutorialAsync(int id, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync($"api/tutorials/{id}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task DeleteTrainingModuleAsync(int tutorialId, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync($"api/tutorials/{tutorialId}/module", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // Fetch the server's canonical template rather than duplicating a potentially stale schema in the app.
    public Task<byte[]> DownloadTutorialImportTemplateAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/tutorials/import-template", cancellationToken);

    // Exercise content is loaded from SQLite so instructor-created items are available on every frontend session.
    public async Task<List<ExerciseDefinition>> GetExercisesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("api/exercises", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ExerciseDefinition>>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty exercise list.");
    }

    // The API performs authoritative validation because client forms are not a trust boundary.
    public async Task CreateExerciseAsync(ExerciseDefinition exercise, CancellationToken cancellationToken = default)
    {
        await CreateExerciseAsync(new ExerciseContentRequest
        {
            Id = exercise.Id,
            Title = exercise.Title,
            Difficulty = exercise.Difficulty,
            Scenario = exercise.Scenario,
            Question = exercise.Question,
            Options = exercise.Options,
            CorrectAnswer = exercise.CorrectAnswer,
            Hint = exercise.Hint,
            Explanation = exercise.Explanation,
            TutorialId = exercise.TutorialId,
            TutorialTitle = exercise.RelatedTutorialTitle,
            ExerciseType = exercise.ExerciseType,
            ArtifactContent = exercise.ArtifactContent
        }, cancellationToken);
    }

    public async Task<int> GenerateTrainingModuleAsync(
        string topic,
        string difficulty,
        int? vulnerabilityId = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/tutorials/generate-module", new GenerateModuleRequest
        {
            Topic = topic,
            Difficulty = difficulty,
            VulnerabilityId = vulnerabilityId
        }, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<GenerateModuleResponse>(JsonOptions, cancellationToken);
        return result?.TutorialId ?? throw new InvalidOperationException("The API returned no generated tutorial ID.");
    }

    public async Task CreateExerciseAsync(ExerciseContentRequest exercise, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/exercises", exercise, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task UpdateExerciseAsync(string id, ExerciseContentRequest exercise, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PutAsJsonAsync(
            $"api/exercises/{Uri.EscapeDataString(id)}", exercise, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // Imported exercise choices carry per-option feedback, which the API validates before committing the file.
    public Task<int> ImportExercisesAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadContentFileAsync("api/exercises/import", filePath, cancellationToken);

    // Escape the stable ID because imported IDs may contain URI-reserved characters.
    public async Task DeleteExerciseAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync($"api/exercises/{Uri.EscapeDataString(id)}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // Keep import templates server-owned to prevent frontend docs and validation rules drifting apart.
    public Task<byte[]> DownloadExerciseImportTemplateAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/exercises/import-template", cancellationToken);

    public Task<byte[]> ExportExercisesAsync(string format, CancellationToken cancellationToken = default) =>
        DownloadFileAsync($"api/exercises/export?format={Uri.EscapeDataString(format)}", cancellationToken);

    // Read SSE incrementally so the tutor panel can render text as it arrives instead of waiting for generation to finish.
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

    // Preview is a separate endpoint so users can inspect duplicate/skipped counts before committing a scan.
    public Task<ScanImportSummary> PreviewScanAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadScanFileAsync("api/uploads/preview", filePath, cancellationToken);

    // Actual persistence happens only after the learner confirms the preview shown in the triage workspace.
    public Task<ScanImportSummary> UploadScanAsync(string filePath, CancellationToken cancellationToken = default) =>
        UploadScanFileAsync("api/uploads/scan", filePath, cancellationToken);

    // Export stays server-generated so CSV escaping matches the API's finding schema.
    public Task<byte[]> ExportVulnerabilitiesAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/data/export", cancellationToken);

    // A binary backup is returned intact; callers choose the local destination.
    public Task<byte[]> DownloadDatabaseBackupAsync(CancellationToken cancellationToken = default) =>
        DownloadFileAsync("api/data/backup", cancellationToken);

    // Return the deletion count so the UI can report a concrete result instead of a generic success message.
    public async Task<int> ClearVulnerabilitiesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync("api/data/vulnerabilities", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ClearDataResult>(JsonOptions, cancellationToken);
        return result?.Deleted ?? throw new InvalidOperationException("The API returned an empty clear-data response.");
    }

    public async Task<(int Exercises, int Tutorials)> ClearTrainingModulesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.DeleteAsync("api/tutorials/modules", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ClearTrainingModulesResult>(JsonOptions, cancellationToken);
        return result is null
            ? throw new InvalidOperationException("The API returned an empty clear-training response.")
            : (result.DeletedExercises, result.DeletedTutorials);
    }

    public async Task<DevToolsCounts> GetDevToolsCountsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("api/devtools/counts", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<DevToolsCounts>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned empty developer-tool counts.");
    }

    public async Task ResetTrainingCatalogAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync("api/devtools/reset-training", content: null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task SeedSampleScanAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync("api/devtools/seed-sample-scan", content: null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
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

    // These DTOs describe the API JSON boundary; UI-specific presentation state belongs in the view models.
    public sealed class DashboardSummary
    {
        public List<VulnerabilityDto> Vulnerabilities { get; set; } = [];
        public SeverityCounts Counts { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int FilteredCount { get; set; }
    }

    // Evidence and remediation stay distinct through deserialization so the inspector cannot relabel scan output as a fix.
    public sealed class VulnerabilityDto
    {
        public int Id { get; set; }
        public int RepresentativeId { get; set; }
        public string? PluginId { get; set; }
        public string? PluginName { get; set; }
        public string? Cve { get; set; }
        public string? Host { get; set; }
        public string? Severity { get; set; }
        public string? HighestSeverity { get; set; }
        public string? Status { get; set; }
        public string? AggregateStatus { get; set; }
        public int AffectedHostCount { get; set; }
        public int ActiveHostCount { get; set; }
        public int RemediatedHostCount { get; set; }
        public List<FindingHostDto> Hosts { get; set; } = [];
        public string? Description { get; set; }
        public string? Evidence { get; set; }
        public string? Remediation { get; set; }
        public string? TriageNote { get; set; }
    }

    public sealed class FindingHostDto
    {
        public int Id { get; set; }
        public string Host { get; set; } = "Unknown host";
        public string Severity { get; set; } = "Unknown";
        public string Status { get; set; } = "Active";
        public string? Evidence { get; set; }
        public string? TriageNote { get; set; }
    }

    // MatchType/Reason are API decisions; the desktop displays them without attempting to infer relevance itself.
    public sealed class TutorialDto
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? StepByStepInstructions { get; set; }
        public string? RelationalTags { get; set; }
        public string MatchType { get; set; } = "General OWASP Reference";
        public string MatchReason { get; set; } = "Included as general OWASP learning material.";
        public List<LinkedExerciseDto> LinkedExercises { get; set; } = [];
    }

    public sealed class LinkedExerciseDto
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Difficulty { get; set; } = "";
    }

    // Keep the search-level notice separate from per-item reasons to explain empty or general fallback results.
    public sealed class TutorialSearchResult
    {
        public List<TutorialDto> Tutorials { get; set; } = [];
        public string? MatchNotice { get; set; }
    }

    // Match the server request shape so manual authoring and JSON imports have the same field names.
    public sealed class TutorialContentRequest
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string StepByStepInstructions { get; set; } = "";
        public string RelationalTags { get; set; } = "";
    }

    public sealed class ExerciseContentRequest
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Difficulty { get; set; } = "Beginner";
        public string Scenario { get; set; } = "";
        public string Question { get; set; } = "";
        public IReadOnlyList<ExerciseOption> Options { get; set; } = [];
        public string CorrectAnswer { get; set; } = "";
        public string Hint { get; set; } = "";
        public string Explanation { get; set; } = "";
        public string ExerciseType { get; set; } = "SingleChoice";
        public string? ArtifactContent { get; set; }
        public int? TutorialId { get; set; }
        public string? TutorialTitle { get; set; }
    }

    private sealed class GenerateModuleRequest
    {
        public string Topic { get; set; } = "";
        public string Difficulty { get; set; } = "Intermediate";
        public int? VulnerabilityId { get; set; }
    }

    private sealed class GenerateModuleResponse
    {
        public int TutorialId { get; set; }
    }

    public sealed class DevToolsCounts
    {
        public bool IsDevelopment { get; set; }
        public int VulnerabilityCount { get; set; }
        public int TutorialCount { get; set; }
        public int ExerciseCount { get; set; }
    }

    private sealed class ContentImportResult
    {
        public int Imported { get; set; }
    }

    // Severity totals intentionally follow the API's active-finding count semantics, not the current page size.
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

    // Preserve parsed/imported/duplicate/skipped distinctions so preview feedback can explain exactly what will be stored.
    public sealed class ScanImportSummary
    {
        public int ParsedRows { get; set; }
        public int ImportedRows { get; set; }
        public int DuplicateRows { get; set; }
        public int SkippedRows { get; set; }
    }

    // Only role and text cross the API boundary; persisted chat UI state remains a local desktop concern.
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

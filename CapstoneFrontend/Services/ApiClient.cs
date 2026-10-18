using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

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

    public ApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("api/dashboard/summary", cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<DashboardSummary>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty dashboard response.");
    }

    public async Task<int> UploadScanAsync(string filePath, CancellationToken cancellationToken = default)
    {
        await using var fileStream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, "file", Path.GetFileName(filePath));

        using var response = await _httpClient.PostAsync("api/uploads/scan", content, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var result = await JsonSerializer.DeserializeAsync<UploadResult>(stream, JsonOptions, cancellationToken);
        return result?.Imported ?? throw new InvalidOperationException("The API returned an empty upload response.");
    }

    public sealed class DashboardSummary
    {
        public List<VulnerabilityDto> Vulnerabilities { get; set; } = [];
        public SeverityCounts Counts { get; set; } = new();
    }

    public sealed class VulnerabilityDto
    {
        public int Id { get; set; }
        public string? Cve { get; set; }
        public string? Host { get; set; }
        public string? Severity { get; set; }
        public string? Status { get; set; }
        public string? Mitigation { get; set; }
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

    private sealed class UploadResult
    {
        public int Imported { get; set; }
    }
}

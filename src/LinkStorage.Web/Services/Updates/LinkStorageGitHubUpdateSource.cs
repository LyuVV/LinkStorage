using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppUp;
using AppUp.GitHub;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinkStorage.Web.Services.Updates;

public sealed class LinkStorageGitHubUpdateSource : IUpdateSource
{
    private const string DefaultApiBaseAddress = "https://api.github.com";
    private const string UserAgentName = "LinkStorage";
    private const string UserAgentVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly ILogger _logger;
    private readonly GitHubUpdateOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _releasesUrl;

    public LinkStorageGitHubUpdateSource(
        GitHubUpdateOptions options,
        HttpClient? httpClient = null,
        ILogger<LinkStorageGitHubUpdateSource>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.Owner) || string.IsNullOrWhiteSpace(options.Repository))
        {
            throw new ArgumentException("GitHub owner and repository must be provided.", nameof(options));
        }

        _logger = logger ?? NullLogger<LinkStorageGitHubUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? HttpDownloader.CreateDefaultClient(Math.Max(1, options.TimeoutSeconds));
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgentName, UserAgentVersion));
        }
        _releasesUrl = BuildReleasesUrl(options);
    }

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _releasesUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ApplyAuthorization(request);

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"GitHub Releases request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
        }

        await using Stream stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        List<GitHubReleaseDto>? releases = await JsonSerializer
            .DeserializeAsync<List<GitHubReleaseDto>>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);

        bool useApiDownloadUrl = !string.IsNullOrWhiteSpace(ResolveToken());
        List<ReleaseInfo> result = releases?
            .Where(release => !release.Draft && !string.IsNullOrWhiteSpace(release.TagName))
            .OrderByDescending(release => release.PublishedAt ?? DateTimeOffset.MinValue)
            .Select(release => release.ToModel(useApiDownloadUrl))
            .ToList() ?? [];

        _logger.LogDebug("Fetched {Count} releases from {Url}.", result.Count, _releasesUrl);
        return result;
    }

    public async Task<DownloadResult> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (string.IsNullOrWhiteSpace(asset.DownloadUrl))
        {
            return DownloadResult.Failed($"Asset '{asset.Name}' has no download URL.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            ApplyAuthorization(request);

            return await HttpDownloader
                .DownloadAsync(_httpClient, request, asset.Sha256, destinationPath, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Asset download failed: {Asset}", asset.Name);
            return DownloadResult.Failed(exception.Message);
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private void ApplyAuthorization(HttpRequestMessage request)
    {
        string? token = ResolveToken();
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private string? ResolveToken()
    {
        if (!string.IsNullOrWhiteSpace(_options.Token))
        {
            return _options.Token;
        }

        string variable = string.IsNullOrWhiteSpace(_options.TokenEnvironmentVariable)
            ? "GITHUB_TOKEN"
            : _options.TokenEnvironmentVariable;
        return Environment.GetEnvironmentVariable(variable);
    }

    private static Uri BuildReleasesUrl(GitHubUpdateOptions options)
    {
        string baseAddress = options.ApiBaseAddress is { } custom
            ? custom.ToString().TrimEnd('/')
            : DefaultApiBaseAddress;
        string owner = Uri.EscapeDataString(options.Owner!);
        string repository = Uri.EscapeDataString(options.Repository!);
        return new Uri($"{baseAddress}/repos/{owner}/{repository}/releases?per_page=20", UriKind.Absolute);
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }

        public ReleaseInfo ToModel(bool useApiDownloadUrl)
        {
            IReadOnlyList<ReleaseAsset> assets = Assets?
                .Select(asset => new ReleaseAsset(
                    asset.Name ?? TagName ?? string.Empty,
                    asset.Size,
                    asset.ResolveDownloadUrl(useApiDownloadUrl),
                    asset.ContentType))
                .ToList() ?? [];

            return new ReleaseInfo(
                TagName ?? string.Empty,
                Name,
                HtmlUrl,
                Body,
                Prerelease,
                PublishedAt,
                assets);
        }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("url")]
        public string? ApiUrl { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("content_type")]
        public string? ContentType { get; set; }

        public string? ResolveDownloadUrl(bool useApiDownloadUrl)
        {
            if (useApiDownloadUrl && !string.IsNullOrWhiteSpace(ApiUrl))
            {
                return ApiUrl;
            }

            return !string.IsNullOrWhiteSpace(BrowserDownloadUrl) ? BrowserDownloadUrl : ApiUrl;
        }
    }
}

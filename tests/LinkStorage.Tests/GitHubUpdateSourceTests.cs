using System.Net;
using System.Text;
using AppUp;
using AppUp.GitHub;
using LinkStorage.Web.Services.Updates;

namespace LinkStorage.Tests;

public class GitHubUpdateSourceTests
{
    private const string ReleasesJson = """
        [
          {
            "tag_name": "LinkStorage-0.9.0",
            "name": "LinkStorage 0.9.0",
            "html_url": "https://github.com/LyuVV/LinkStorage/releases/tag/LinkStorage-0.9.0",
            "body": "Release notes.",
            "prerelease": false,
            "draft": false,
            "published_at": "2026-12-26T10:00:00Z",
            "assets": [
              {
                "name": "LinkStorage-0.9.0-win-x64.zip",
                "size": 4,
                "url": "https://api.github.com/repos/LyuVV/LinkStorage/releases/assets/123",
                "browser_download_url": "https://github.com/LyuVV/LinkStorage/releases/download/LinkStorage-0.9.0/LinkStorage-0.9.0-win-x64.zip",
                "content_type": "application/zip"
              }
            ]
          }
        ]
        """;

    [Fact]
    public async Task GetReleasesAsync_UsesApiAssetUrlAndBearerTokenWhenTokenIsSet()
    {
        HttpRequestMessage? captured = null;
        using var client = new HttpClient(new StubHandler(request =>
        {
            captured = request;
            return JsonResponse(ReleasesJson);
        }));
        using var source = new LinkStorageGitHubUpdateSource(new GitHubUpdateOptions
        {
            Owner = "LyuVV",
            Repository = "LinkStorage",
            Token = "test-token"
        }, client);

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("LinkStorage-0.9.0", release.TagName);
        Assert.Equal("Release notes.", release.Body);
        ReleaseAsset asset = Assert.Single(release.Assets);
        Assert.Equal(
            "https://api.github.com/repos/LyuVV/LinkStorage/releases/assets/123",
            asset.DownloadUrl);
        Assert.NotNull(captured);
        Assert.Equal("Bearer", captured!.Headers.Authorization?.Scheme);
        Assert.Equal("test-token", captured.Headers.Authorization?.Parameter);
        Assert.Contains("application/json", captured.Headers.Accept.ToString());
    }

    [Fact]
    public async Task GetReleasesAsync_UsesBrowserDownloadUrlWithoutToken()
    {
        using var client = new HttpClient(new StubHandler(_ => JsonResponse(ReleasesJson)));
        using var source = new LinkStorageGitHubUpdateSource(new GitHubUpdateOptions
        {
            Owner = "LyuVV",
            Repository = "LinkStorage",
            TokenEnvironmentVariable = "LINKSTORAGE_TEST_MISSING_GITHUB_TOKEN"
        }, client);

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseAsset asset = Assert.Single(Assert.Single(releases).Assets);
        Assert.Equal(
            "https://github.com/LyuVV/LinkStorage/releases/download/LinkStorage-0.9.0/LinkStorage-0.9.0-win-x64.zip",
            asset.DownloadUrl);
    }

    [Fact]
    public async Task DownloadAssetAsync_UsesApiAssetUrlWithOctetStreamAndWritesFile()
    {
        string destination = Path.Combine(
            Path.GetTempPath(),
            $"linkstorage-asset-{Guid.NewGuid():N}.zip");
        try
        {
            HttpRequestMessage? captured = null;
            using var client = new HttpClient(new StubHandler(request =>
            {
                captured = request;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3, 4])
                };
            }));
            using var source = new LinkStorageGitHubUpdateSource(new GitHubUpdateOptions
            {
                Owner = "LyuVV",
                Repository = "LinkStorage",
                Token = "test-token"
            }, client);
            var asset = new ReleaseAsset(
                "LinkStorage-0.9.0-win-x64.zip",
                4,
                "https://api.github.com/repos/LyuVV/LinkStorage/releases/assets/123",
                "application/zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded, result.Error);
            Assert.Equal(destination, result.FilePath);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(destination));
            Assert.NotNull(captured);
            Assert.Equal("Bearer", captured!.Headers.Authorization?.Scheme);
            Assert.Equal("test-token", captured.Headers.Authorization?.Parameter);
            string accept = captured.Headers.Accept.ToString();
            Assert.Contains("application/octet-stream", accept);
            Assert.DoesNotContain("application/json", accept);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task DownloadAssetAsync_WhenGitHubReturnsNotFound_ReturnsReadableError()
    {
        string destination = Path.Combine(
            Path.GetTempPath(),
            $"linkstorage-asset-{Guid.NewGuid():N}.zip");
        try
        {
            using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"error":"Not Found"}""", Encoding.UTF8, "application/json")
            }));
            using var source = new LinkStorageGitHubUpdateSource(new GitHubUpdateOptions
            {
                Owner = "LyuVV",
                Repository = "LinkStorage",
                Token = "test-token"
            }, client);
            var asset = new ReleaseAsset(
                "LinkStorage-0.9.0-win-x64.zip",
                4,
                "https://api.github.com/repos/LyuVV/LinkStorage/releases/assets/123",
                "application/zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.False(result.Succeeded);
            Assert.Contains("Download failed with status 404 (Not Found).", result.Error);
            Assert.Contains("""{"error":"Not Found"}""", result.Error);
            Assert.False(File.Exists(destination));
        }
        finally
        {
            File.Delete(destination);
        }
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}

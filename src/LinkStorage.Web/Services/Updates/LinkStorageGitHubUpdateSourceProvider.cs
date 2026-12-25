using AppUp;
using AppUp.GitHub;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Services.Updates;

public sealed class LinkStorageGitHubUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "GitHub";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        GitHubUpdateOptions options = services.GetRequiredService<IOptions<GitHubUpdateOptions>>().Value;
        ILogger<LinkStorageGitHubUpdateSource>? logger = services.GetService<ILogger<LinkStorageGitHubUpdateSource>>();
        return new LinkStorageGitHubUpdateSource(options, logger: logger);
    }
}

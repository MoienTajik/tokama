using Microsoft.Extensions.DependencyInjection;

namespace Tokama.Shared.GitHub;

public static class GitHubServiceCollectionExtensions
{
    /// <summary>Registers <see cref="GitHubReleases"/> and its client.</summary>
    public static IServiceCollection AddGitHubReleases(this IServiceCollection services)
    {
        services.AddHttpClient(GitHubReleases.HttpClientName)
            .ConfigureHttpClient(client =>
            {
                // Room for the list of releases: one with its files is about 12 KB, but a release's text may be
                // 125,000 characters, and a limit that is too small would stop every check from then on.
                client.Timeout = TimeSpan.FromSeconds(30);
                client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
                // GitHub refuses a request without a user agent. No version and no id: it says nothing about this copy.
                client.DefaultRequestHeaders.UserAgent.ParseAdd("tokama");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false,
                ActivityHeadersPropagator = null,
            })
            .RemoveAllLoggers();
        services.AddSingleton<GitHubReleases>();
        return services;
    }
}

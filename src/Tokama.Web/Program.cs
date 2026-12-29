using Tokama.Features.ApiKeys;
using Tokama.Features.Appearance;
using Tokama.Features.Auth;
using Tokama.Features.Books;
using Tokama.Features.DigestPage;
using Tokama.Features.Digests;
using Tokama.Features.Feedback;
using Tokama.Features.Feeds;
using Tokama.Features.Fetching;
using Tokama.Features.Icons;
using Tokama.Features.Interests;
using Tokama.Features.Notifications;
using Tokama.Features.Onboarding;
using Tokama.Features.Pruning;
using Tokama.Features.Saves;
using Tokama.Features.Schedules;
using Tokama.Features.Tags;
using Tokama.Features.Updates;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;

namespace Tokama.Web;

// A sealed class, not a static one: WebApplicationFactory<Program> needs a type argument.
public sealed class Program
{
    private Program()
    {
    }

    /// <summary>
    /// Runs the app, or a command beside a running one. A command is a first argument that is not a setting (no
    /// <c>=</c>, no leading <c>-</c>), one line here each. Any other such word is refused: a typing error must not start
    /// a second server.
    /// </summary>
    public static int Main(string[] args) => args switch
    {
        ["reset-password"] => TokamaHost.RunCommand(
            () => CreateApp([TokamaHost.QuietConsole]), services => services.GetRequiredService<PasswordReset>().RunAsync()),
        ["restore"] => TokamaHost.RunCommand(
            () => CreateApp([TokamaHost.QuietConsole]),
            services => Task.FromResult(services.GetRequiredService<DatabaseRestore>().List())),
        ["restore", var from] => TokamaHost.RunCommand(
            () => CreateApp([TokamaHost.QuietConsole]),
            services => Task.FromResult(services.GetRequiredService<DatabaseRestore>().Restore(from, Console.OpenStandardInput))),
        // Asking what there is must not start a second app either: its workers would claim work before the port fails.
        ["--help" or "-h", ..] => TokamaHost.Help("Usage: tokama [reset-password | restore [<name> | -]]"),
        [var first, ..] when !first.StartsWith('-') && !first.Contains('=', StringComparison.Ordinal) =>
            TokamaHost.UnknownCommand("Unknown command. Usage: tokama [reset-password | restore [<name> | -]]"),
        _ => TokamaHost.Run(() => CreateApp(args)),
    };

    public static WebApplication CreateApp(string[] args)
    {
        var app = CreateBuilder(args).Build();
        app.UseTokama();
        return app;
    }

    /// <summary>The builder with the features added. The test hosts change it before they build.</summary>
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddTokamaWeb(
            new AuthFeature(),
            new DigestPageFeature(),
            new FeedbackFeature(),
            new FeedsFeature(),
            new TagsFeature(),
            new AppearanceFeature(),
            new InterestsFeature(),
            new SchedulesFeature(),
            new ApiKeysFeature(),
            new DigestsFeature(),
            new PruningFeature(), // before Notifications: its line on Today comes first
            new NotificationsFeature(),
            new OnboardingFeature(),
            new SavesFeature(),
            new BooksFeature(),
            new IconsFeature(),
            new FetchingFeature(),
            new UpdatesFeature());
        return builder;
    }
}

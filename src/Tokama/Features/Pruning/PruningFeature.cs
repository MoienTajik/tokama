using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tokama.Features.Pruning.Components.CopyMissing;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Pruning;

/// <summary>
/// A nightly copy of the database, with a line on Today when that stops working, then a daily pass that keeps <c>items</c> bounded, drops feeds nobody follows and deletes saved texts that are old or over
/// the cap. On <c>items</c> and <c>save_texts</c> it only deletes; on <c>feeds</c> it
/// writes <c>orphaned_at</c> and deletes; in <c>save_digest_notes</c> it adds a row that says why a text it deleted gets no
/// note. It writes no other table.
/// </summary>
public sealed class PruningFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        context.AddOptions<PruningOptions>();
        context.Services.AddSingleton<PruneRunner>();
        context.AddWorker<PruningWorker>();
        context.Services.AddScoped(services => new CopyWatch(
            services.GetRequiredService<DatabaseCopies>(), services.GetRequiredService<TokamaDbContext>(),
            services.GetRequiredService<IOptions<PruningOptions>>().Value, services.GetRequiredService<TimeProvider>()));
        context.AddSlot<CopyMissingViewComponent>(PageSlots.TodayNotice);
    }
}

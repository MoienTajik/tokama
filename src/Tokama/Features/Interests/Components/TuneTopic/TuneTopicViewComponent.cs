using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Data;

namespace Tokama.Features.Interests.Components.TuneTopic;

/// <summary>The result of the last press, or an offer. Never both.</summary>
internal sealed record TuneTopicModel(TunedTopic? Done, TuneOffer? Offer)
{
    /// <summary>A weight as the reader sees it: the list writes "med", the form says Medium.</summary>
    public static string Word(string weight) => weight == "med" ? "medium" : weight;
}

/// <summary>Under the picks of <c>/today</c>: the offer to lower a topic, what the last press changed, or nothing.</summary>
public sealed class TuneTopicViewComponent(TokamaDbContext db, TimeProvider clock) : ViewComponent
{
    /// <summary>The TempData flag of a press, for one look: true when the press is the list's last change, false after "Keep it".</summary>
    public const string PressedFlag = "Interests.Tuned";

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        var pressed = ViewContext.TempData[PressedFlag] as bool?;
        if (pressed == false)
        {
            return Content("");
        }

        var done = pressed == true ? await TopicTuning.LastAsync(db, ct) : null;
        var offer = done is null && await TopicTuning.OffersAsync(db, clock.GetUtcNow(), ct) is [var first, ..] ? first : null;
        return done is null && offer is null
            ? Content("")
            : View("/Features/Interests/Components/TuneTopic/Default.cshtml", new TuneTopicModel(done, offer));
    }
}

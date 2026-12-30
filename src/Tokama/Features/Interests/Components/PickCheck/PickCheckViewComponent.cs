using Microsoft.AspNetCore.Mvc;
using Tokama.Features.Interests.PickQuiz;
using Tokama.Shared.Data;

namespace Tokama.Features.Interests.Components.PickCheck;

internal sealed record PickCheckModel(QuizState State, QuizWords Words);

/// <summary>The top of <c>/interests</c>: the offer of a quiz, the way back into one, its outcome, or nothing.</summary>
public sealed class PickCheckViewComponent(TokamaDbContext db, TimeProvider clock) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        var state = await QuizStore.StateAsync(db, clock.GetUtcNow(), ct);
        return state.Quiz is null && !state.CanStart
            ? Content("")
            : View("/Features/Interests/Components/PickCheck/Default.cshtml",
                new PickCheckModel(state, await QuizWords.LoadAsync(db, clock.GetUtcNow(), ct)));
    }
}

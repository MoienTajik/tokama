using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Feedback.Components;

/// <summary>The antiforgery token and the script for the buttons that <c>/today</c> renders.</summary>
public sealed class TodayFeedbackViewComponent : ViewComponent
{
    public IViewComponentResult Invoke() => View("/Features/Feedback/Components/TodayFeedback.cshtml");
}

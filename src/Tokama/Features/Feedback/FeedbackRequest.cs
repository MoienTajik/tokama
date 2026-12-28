using System.Text.Json.Serialization;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Feedback;

/// <summary>The body of <c>POST /api/feedback</c>: ids and fixed words, never text. An unknown field, or an id sent as text, is a bad request.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
internal sealed record FeedbackRequest(
    long? PickId = null, long? DigestId = null, long? ItemId = null, string? Action = null, string? Reason = null)
{
    /// <summary>What a valid body about a pick asks for; null for every other body.</summary>
    public (long PickId, FeedbackAction Action, RatingReason? Reason)? ForPick()
    {
        FeedbackAction? action = Action switch
        {
            "click" => FeedbackAction.Click,
            "worth_it" => FeedbackAction.WorthIt,
            "not_interested" => FeedbackAction.NotInterested,
            "mark_read" => FeedbackAction.MarkRead,
            "mark_unread" => FeedbackAction.MarkUnread,
            "undo" => FeedbackAction.Undo,
            _ => null,
        };
        RatingReason? reason = Reason switch
        {
            "off-topic" => RatingReason.OffTopic,
            "shallow" => RatingReason.Shallow,
            "duplicate" => RatingReason.Duplicate,
            "already-knew" => RatingReason.AlreadyKnew,
            _ => null,
        };
        var reasonFits = action == FeedbackAction.NotInterested ? reason is not null : Reason is null;
        return PickId is { } pickId && DigestId is null && ItemId is null && action is { } known && reasonFits
            ? (pickId, known, reason)
            : null;
    }

    /// <summary>What a valid body about an article that was not picked asks for; null for every other body.</summary>
    public (long DigestId, long ItemId, FeedbackAction Action)? ForMiss()
    {
        FeedbackAction? action = Action switch
        {
            "should_have_picked" => FeedbackAction.ShouldHavePicked,
            "undo_should_have_picked" => FeedbackAction.UndoShouldHavePicked,
            _ => null,
        };
        return DigestId is { } digestId && ItemId is { } itemId && PickId is null && Reason is null && action is { } known
            ? (digestId, itemId, known)
            : null;
    }
}

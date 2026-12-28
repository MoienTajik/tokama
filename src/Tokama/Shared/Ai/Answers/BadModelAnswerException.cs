namespace Tokama.Shared.Ai.Answers;

/// <summary>
/// The model's answer is not the JSON object that was asked for. The only constructor uses a fixed message, so model text can
/// never travel in this exception into a log.
/// </summary>
public sealed class BadModelAnswerException : Exception
{
    public const string FixedMessage = "model answer is not the expected JSON object";

    public BadModelAnswerException() : base(FixedMessage)
    {
    }
}

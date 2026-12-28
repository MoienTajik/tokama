namespace Tokama.Shared.Data;

/// <summary>
/// A reason not to start that the owner can act on. Its message is fixed text, and that text is all there is: no inner
/// exception, and no stack trace where the exception is written out. So no path, SQL or row reaches a log through it.
/// </summary>
#pragma warning disable CA1032 // No constructor that takes an inner exception, and none without a message.
public sealed class DatabaseStartException(string message) : Exception(message)
#pragma warning restore CA1032
{
    public override string ToString() => Message;
}

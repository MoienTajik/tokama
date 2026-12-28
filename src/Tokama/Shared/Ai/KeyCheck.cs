namespace Tokama.Shared.Ai;

/// <summary>The outcome of a key check. Deliberately carries no message, so nothing in it can hold the key.</summary>
public enum KeyCheck
{
    Valid,
    Invalid,
    Unreachable,
}

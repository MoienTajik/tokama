namespace Tokama.Shared.Ai;

/// <summary>The outcome of a key check. Deliberately carries no message, so nothing in it can hold the key.</summary>
public enum KeyCheck
{
    /// <summary>The provider accepted a request, so the key can pay for one.</summary>
    Works,

    /// <summary>The provider does not take this key.</summary>
    Refused,

    /// <summary>The key is right and may not use the model.</summary>
    ModelNotAllowed,

    /// <summary>The account has no credit left.</summary>
    NoCredit,

    /// <summary>The account or its workspace is at a spend limit.</summary>
    LimitReached,

    /// <summary>The provider has a problem with the account's billing.</summary>
    BillingProblem,

    /// <summary>No clear answer. It says nothing about the key.</summary>
    Unknown,
}

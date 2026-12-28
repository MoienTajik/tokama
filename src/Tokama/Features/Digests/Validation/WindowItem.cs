namespace Tokama.Features.Digests.Validation;

/// <summary>An item as the model saw it. Title and Summary must be exactly the strings sent in the prompt.</summary>
public sealed record WindowItem(string Title, string Summary);

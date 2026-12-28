namespace Tokama.Features.Interests;

/// <summary>A text field below the form's tabs, as <c>_Field.cshtml</c> draws it.</summary>
public sealed record FormField(string Id, string Name, string Label, string Help, string Value, string? Error, bool OneLine = false);

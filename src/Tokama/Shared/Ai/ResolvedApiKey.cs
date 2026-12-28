using System.Text.Json.Serialization;

namespace Tokama.Shared.Ai;

/// <summary>
/// A key ready to use. A class, not a record: <c>ToString()</c> and serialization never include <see cref="Key"/>.
/// Keep it in a local variable. Never put it in a field, a cache, a log line or an exception.
/// A constructor sets every value: System.Text.Json refuses to serialize a type that has a <c>required</c> property
/// marked <c>[JsonIgnore]</c>, so <c>required</c> members would make serialization throw instead of skip the key.
/// </summary>
/// <param name="provider">The provider id.</param>
/// <param name="model">The model id.</param>
/// <param name="key">The API key itself.</param>
/// <param name="stamp">Opaque to callers: it names the stored row this key was read from. Give it back to <see cref="IApiKeySource.MarkRefusedAsync"/>.</param>
public sealed class ResolvedApiKey(string provider, string model, string key, string stamp)
{
    public string Provider { get; } = provider;

    public string Model { get; } = model;

    [JsonIgnore]
    public string Key { get; } = key;

    public string Stamp { get; } = stamp;

    public override string ToString() => $"{Provider}/{Model}";
}

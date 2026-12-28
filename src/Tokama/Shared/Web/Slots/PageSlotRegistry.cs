namespace Tokama.Shared.Web.Slots;

/// <summary>
/// The view components registered per slot, in registration order (which follows the host's feature list).
/// Filled while features register; read-only afterwards. One instance per host, created by TokamaHost.
/// </summary>
public sealed class PageSlotRegistry
{
    private readonly Dictionary<string, List<Type>> _slots = new(StringComparer.Ordinal);

    public IReadOnlyList<Type> ComponentsFor(string slot) =>
        _slots.TryGetValue(slot, out var components) ? components : [];

    private readonly HashSet<(string Slot, Type Component)> _signedOutToo = [];

    private bool _frozen;

    /// <summary>True when the component is also rendered for a request that is not signed in.</summary>
    public bool IsForSignedOutToo(string slot, Type component) => _signedOutToo.Contains((slot, component));

    internal void Freeze() => _frozen = true;

    internal void Add(string slot, Type component, bool signedOutToo)
    {
        if (_frozen)
        {
            throw new InvalidOperationException("Page slots are registered in AddServices only; the registry is read-only once features have registered.");
        }

        if (!PageSlots.All.Contains(slot))
        {
            throw new InvalidOperationException($"'{slot}' is not a page slot. Use a constant from PageSlots.");
        }

        if (!_slots.TryGetValue(slot, out var components))
        {
            components = [];
            _slots[slot] = components;
        }

        if (components.Contains(component))
        {
            throw new InvalidOperationException($"{component.Name} is registered for slot '{slot}' more than once.");
        }

        components.Add(component);
        if (signedOutToo)
        {
            _signedOutToo.Add((slot, component));
        }
    }
}

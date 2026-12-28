using System.Globalization;
using System.Text;

namespace Tokama.Shared.Data;

/// <summary>
/// The command <c>tokama restore</c>. It works on files only and never opens the database as the app does, so it runs
/// also when the app can't start. Every refusal is a <see cref="DatabaseStartException"/> with fixed text.
/// </summary>
public sealed class DatabaseRestore
{
    private readonly string _root;
    private readonly DatabaseCopies _copies;
    private readonly TimeProvider _time;

    internal DatabaseRestore(string root, DatabaseCopies copies, TimeProvider time)
    {
        _root = root;
        _copies = copies;
        _time = time;
    }

    /// <summary>What there is to put back. It takes no lock: it works beside a running Tokama.</summary>
    public string List()
    {
        var copies = _copies.List();
        return copies.Count == 0
            ? Lines(copies)
            : $"{Lines(copies)}\n\nTo put one back, stop Tokama and run this again with the name at the end:\n  docker compose stop\n  docker compose run --rm tokama restore {copies[0].Name}";
    }

    /// <summary>Puts a copy back.</summary>
    /// <param name="from">The name of a copy, or <c>-</c> for a file on <paramref name="input"/>.</param>
    public string Restore(string from, Func<Stream> input)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(input);
        using var held = DataFolderLock.TryTake(_root)
            ?? throw new DatabaseStartException("Tokama is running, so nothing was changed. Stop it first:  docker compose stop");

        var name = from == "-" ? null : from;
        var restored = _copies.Restore(name, name is null ? input() : Stream.Null, _time.GetUtcNow())
            ?? throw new DatabaseStartException(
                $"There is no copy with that name, so nothing was changed. Take a name from this list:\n{Lines(_copies.List())}");

        var said = new StringBuilder($"Put back: {name ?? "your file."}\n");
        if (restored.Kept is { } kept)
        {
            // What was damaged is kept too, but putting it back is not on offer.
            var undo = restored.CanBePutBack ? ", so you can undo this." : ".";
            said.Append(CultureInfo.InvariantCulture, $"What was there before is kept as {kept}{undo}\n");
        }

        if (restored.SignedOut)
        {
            said.Append("Every browser and extension is signed out. The password is the one from the day of the copy.\n");
        }

        return said.Append("Start Tokama:  docker compose up -d").ToString();
    }

    private static string Lines(IReadOnlyList<StoredCopy> copies)
    {
        if (copies.Count == 0)
        {
            return "There are no copies yet. Tokama makes one every night.";
        }

        var width = Math.Max(46, copies.Max(copy => copy.Name.Length) + 2);
        var lines = copies.Select(copy =>
        {
            var size = string.Create(CultureInfo.InvariantCulture, $"{(copy.Bytes + (1024 * 1024) - 1) / 1024 / 1024} MB");
            var kind = copy.Kind switch
            {
                CopyKind.Nightly => "nightly",
                CopyKind.BeforeUpdate => $"before the update to {copy.Version}",
                _ => "replaced by a restore",
            };
            return $"  {copy.Name.PadRight(width)}{size,-8}{kind}";
        });
        return $"Copies you can put back, the newest first:\n\n{string.Join('\n', lines)}";
    }
}

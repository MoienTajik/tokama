namespace Tokama.Shared.Data;

/// <summary>
/// Keeps a second Tokama away from the same data folder, for as long as this one runs. The file stays when the lock is
/// released: deleting it would let two processes each hold a lock on a file of the same name.
/// </summary>
public sealed class DataFolderLock : IDisposable
{
    private readonly FileStream _file;

    private DataFolderLock(FileStream file) => _file = file;

    public static DataFolderLock Take(string root) =>
        TryTake(root) ?? throw new DatabaseStartException("Another Tokama is using this data folder. Stop it first.");

    /// <summary>The lock, or null when another process has it.</summary>
    public static DataFolderLock? TryTake(string root)
    {
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            return new DataFolderLock(new FileStream(Path.Combine(root, "tokama.lock"), options));
        }
        catch (IOException e) when (IsHeld(e))
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseStartException("Tokama can't open tokama.lock in its data folder. Check the folder and the file's owner.");
        }
    }

    public void Dispose() => _file.Dispose();

    /// <summary>The number of "somebody else has the lock": EWOULDBLOCK on Linux and macOS, a sharing violation on Windows.</summary>
    internal static bool IsHeld(IOException e)
    {
        if (OperatingSystem.IsWindows())
        {
            return e.HResult == unchecked((int)0x80070020);
        }

        return e.HResult == (OperatingSystem.IsLinux() ? 11 : 35);
    }
}

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Tokama.Shared.Hosting;

/// <summary>The settings under <c>Shared</c> that name the data folder.</summary>
public sealed class DataFolderOptions
{
    /// <summary><c>Shared:DataFolder</c>. Empty means the default of <see cref="Shared.Hosting.DataFolder"/>.</summary>
    public string? DataFolder { get; set; }
}

/// <summary>
/// The folder that holds what the app keeps outside the database. It is checked at start, before any worker runs: it
/// must lie outside the app's own files, take writes, and its key folder must be open to the app's user only. The mode
/// of a folder that exists is never changed.
/// </summary>
public sealed class DataFolder
{
    private const string _unwritable =
        "Tokama can't write to its data folder. Check the volume and that user 1654 owns it.";

    private const string _served =
        "Tokama's data folder can't be inside the app's own files. Set Shared:DataFolder to another folder.";

    private const string _open = "The keys folder in Tokama's data folder is open to other users. Make it private: chmod 700 "
        + "on that folder. If the disk doesn't keep such rights, as a network share or a Windows folder doesn't, use a Docker "
        + "volume instead.";

    public DataFolder(IOptions<DataFolderOptions> options, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        Root = Resolve(options.Value, environment);
        Keys = KeysIn(Root);
    }

    public string Root { get; }

    /// <summary>The Data Protection key ring. Who can read it can read every stored secret.</summary>
    public string Keys { get; }

    internal static void Add(IServiceCollection services)
    {
        services.AddOptions<DataFolderOptions>()
            .BindConfiguration("Shared")
            // In this order: a folder inside the app's files is refused before anything is made there.
            .Validate<IWebHostEnvironment>(
                (options, environment) => !IsInsideTheApp(Resolve(options, environment), environment), _served)
            .Validate<IWebHostEnvironment>(
                (options, environment) => IsInsideTheApp(Resolve(options, environment), environment)
                    || CanWrite(Resolve(options, environment)),
                _unwritable)
            .Validate<IHostEnvironment>((options, environment) => IsPrivate(Resolve(options, environment)), _open)
            .ValidateOnStart();
        services.AddSingleton<DataFolder>();
    }

    private static string Resolve(DataFolderOptions options, IHostEnvironment environment)
    {
        if (!string.IsNullOrEmpty(options.DataFolder))
        {
            return Path.GetFullPath(options.DataFolder);
        }

        // In Development nobody has to set anything; in the image the volume is mounted at /data.
        return environment.IsDevelopment()
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                "tokama")
            : Path.GetFullPath("/data");
    }

    private static string KeysIn(string root) => Path.Combine(root, "keys");

    /// <summary>Under the web root, or under the folder the app runs from: what a mistake could serve or ship.</summary>
    private static bool IsInsideTheApp(string root, IWebHostEnvironment environment) =>
        IsInside(KeysIn(root), Path.Combine(environment.ContentRootPath, "wwwroot"))
        || IsInside(KeysIn(root), AppContext.BaseDirectory);

    // Without case: a refusal too many is better than a key folder in the web root of a Mac.
    private static bool IsInside(string path, string folder) =>
        path.StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Creates the key folder when it is missing, then writes a file there and removes it.</summary>
    private static bool CanWrite(string root)
    {
        try
        {
            var keys = KeysIn(root);
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(keys);
            }
            else
            {
                Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var probe = Path.Combine(keys, Path.GetRandomFileName());
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True for a folder that is missing: <see cref="CanWrite"/> reports that.</summary>
    private static bool IsPrivate(string root)
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists(KeysIn(root)))
        {
            return true;
        }

        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(KeysIn(root)) & others) == 0;
    }
}

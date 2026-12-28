namespace Tokama.Tests.Features.Saves;

/// <summary>The <c>extension/</c> folder of the repository.</summary>
internal static class ExtensionFiles
{
    private static readonly string _folder = Find();

    public static string Path(string file) => System.IO.Path.Combine(_folder, file);

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Tokama.sln")))
        {
            dir = dir.Parent;
        }

        return System.IO.Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Tokama.sln not found above " + AppContext.BaseDirectory),
            "extension");
    }
}

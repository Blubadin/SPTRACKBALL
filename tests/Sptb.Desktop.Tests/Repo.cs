namespace Sptb.Desktop.Tests;

/// <summary>Paths of the repository the tests run in (found from the test output directory, so it works in any worktree).</summary>
internal static class Repo
{
    public static string Root { get; } = Find();

    public static string Desktop => Path.Combine(Root, "src", "Sptb.Desktop");

    public static IEnumerable<string> DesktopFiles(string pattern) =>
        Directory.EnumerateFiles(Desktop, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SPTRACKBALL.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("SPTRACKBALL.slnx not found above " + AppContext.BaseDirectory);
    }
}

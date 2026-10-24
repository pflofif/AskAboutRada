namespace Rada.Pipeline.Tests;

/// <summary>Paths into tests/fixtures: two real plenary days around bill 5599, see tests/fixtures/README.md.</summary>
internal static class Fixtures
{
    public static DirectoryInfo Root { get; } = FindRoot();

    public static string Path(string relative) => System.IO.Path.Combine(Root.FullName, relative);

    private static DirectoryInfo FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "AskAboutRada.slnx")))
            {
                return new DirectoryInfo(System.IO.Path.Combine(directory.FullName, "tests", "fixtures"));
            }
        }

        throw new DirectoryNotFoundException("Repository root (AskAboutRada.slnx) not found above the test binaries.");
    }
}

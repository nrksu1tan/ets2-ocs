namespace Ocs.Tests;

static class Samples
{
    public static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "Ocs.slnx"))) d = d.Parent;
            return Path.Combine(d?.FullName ?? ".", "samples", "local");
        }
    }

    public static bool Present => File.Exists(Game("autosave"));
    public static string Game(string slot) => Path.Combine(Root, slot, "game.sii");
    public static string Info(string slot) => Path.Combine(Root, slot, "info.sii");

    public static IEnumerable<string> AllGames() =>
        Directory.Exists(Root) ? Directory.GetDirectories(Root).Select(d => Path.Combine(d, "game.sii")).Where(File.Exists) : [];
}

public sealed class SamplesFactAttribute : FactAttribute
{
    public SamplesFactAttribute()
    {
        if (!Samples.Present) Skip = "samples/local not present (real saves are not committed)";
    }
}

namespace HomelabDiagram.Core.Tests;

static class Repo
{
    public static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !File.Exists(Path.Combine(d.FullName, "HomelabDiagram.slnx"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("repo root not found");
        }
    }

    public static string Path_(params string[] parts) => Path.Combine([Root, .. parts]);
}

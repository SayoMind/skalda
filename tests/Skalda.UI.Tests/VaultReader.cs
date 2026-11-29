using Skalda.Core;
using Skalda.Core.Model;

namespace Skalda.UI.Tests;

/// <summary>Reads what the app stored, after it has been closed.</summary>
public static class VaultReader
{
    public sealed record Line(string Type, string Text, int Depth);

    /// <summary>The content of the page titled <paramref name="title"/>, in document order.</summary>
    public static List<Line> Page(string vaultDir, string title)
    {
        using var ws = Workspace.Open(vaultDir);
        var page = ws.Blocks.GetPageTree().First(p => p.Title == title);
        var lines = new List<Line>();
        void Walk(string parent, int depth)
        {
            foreach (var b in ws.Blocks.GetChildren(parent))
            {
                lines.Add(new Line(b.Type, b.IsPageLike ? ws.Blocks.GetTitle(b.Id) : b.Content.PlainText, depth));
                if (!b.IsPageLike) Walk(b.Id, depth + 1);
            }
        }
        Walk(page.Id, 0);
        return lines;
    }

    public static RichText FirstContent(string vaultDir, string title, string type)
    {
        using var ws = Workspace.Open(vaultDir);
        var page = ws.Blocks.GetPageTree().First(p => p.Title == title);
        return ws.Blocks.GetPageContent(page.Id).First(b => b.Type == type).Content;
    }
}

using Skalda.Core.Editing;

namespace Skalda.Core.Tests;

public sealed class FakeClock(long start = 1_800_000_000_000) : IClock
{
    public long NowMs { get; private set; } = start;
    public void Advance(TimeSpan by) => NowMs += (long)by.TotalMilliseconds;
}

/// <summary>A workspace in a fresh temp folder, deleted on dispose.</summary>
public sealed class TestVault : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
    public FakeClock Clock { get; } = new();
    public Workspace Ws { get; private set; }
    public Editor Editor { get; private set; }

    public TestVault()
    {
        Ws = Workspace.Create(Root, "Test", Clock);
        Editor = Ws.CreateEditor();
    }

    public void Reopen()
    {
        Ws.Dispose();
        Ws = Workspace.Open(Root, Clock);
        Editor = Ws.CreateEditor();
    }

    /// <summary>Creates a root page and returns its id.</summary>
    public string Page(string title, string? parent = null)
    {
        var op = Ops.CreatePage(parent, Ws.Blocks.KeyAtEnd(parent), title);
        Editor.Commit(op);
        return op.Block.Id;
    }

    public string Para(string parent, string text)
    {
        var op = Ops.Paragraph(parent, Ws.Blocks.KeyAtEnd(parent), text);
        Editor.Commit(op);
        return op.Block.Id;
    }

    public void Dispose()
    {
        Ws.Dispose();
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}

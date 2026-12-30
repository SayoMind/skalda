using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Assets;

public class AssetStoreTests
{
    private static MemoryStream Bytes(string s) => new(Encoding.UTF8.GetBytes(s));

    [Fact]
    public void Import_IsContentAddressed_AndDeduplicated()
    {
        using var t = new TestVault();
        var a = t.Ws.Assets.Import(Bytes("hello"), "Photo.PNG");
        var b = t.Ws.Assets.Import(Bytes("hello"), "copy.png");

        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", a.Hash);
        Assert.Equal(a, b);
        Assert.Equal(("png", "image/png", 5L, "Photo.PNG"), (a.Ext, a.Mime, a.Size, a.OriginalName));
        var path = t.Ws.Assets.GetPath(a);
        Assert.Equal(Path.Combine(t.Root, "assets", "2c", a.Hash + ".png"), path);
        Assert.Equal("hello", File.ReadAllText(path));
        Assert.Single(t.Ws.Assets.List());
        Assert.Equal(a, t.Ws.Assets.Resolve(a.Reference));
        Assert.Empty(Directory.GetFiles(Path.Combine(t.Root, "assets"), "*.tmp"));
    }

    [Fact]
    public void Import_SanitizesExtension()
    {
        using var t = new TestVault();
        Assert.Equal("bin", t.Ws.Assets.Import(Bytes("x"), "noext").Ext);
        Assert.Equal("bin", t.Ws.Assets.Import(Bytes("y"), "evil.p/ng..").Ext);
    }

    [Fact]
    public void CollectGarbage_KeepsReferenced_RemovesOrphans()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var inBlock = t.Ws.Assets.Import(Bytes("img"), "a.png");
        var asIcon = t.Ws.Assets.Import(Bytes("icon"), "i.png");
        var orphan = t.Ws.Assets.Import(Bytes("orphan"), "o.png");

        t.Editor.Commit(Ops.CreateBlock(BlockTypes.Image, page, "V", props: new JsonObject { ["src"] = inBlock.Reference }));
        t.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "P", Icon = asIcon.Reference }));

        Assert.Equal(1, t.Ws.Assets.CollectGarbage());
        Assert.Null(t.Ws.Assets.Get(orphan.Hash));
        Assert.False(File.Exists(t.Ws.Assets.GetPath(orphan)));
        Assert.NotNull(t.Ws.Assets.Get(inBlock.Hash));
        Assert.NotNull(t.Ws.Assets.Get(asIcon.Hash));
    }

    [Fact]
    public void AssetInRevisionSurvivesBlockRemovalUntilPagePurge()
    {
        using var t = new TestVault();
        var page = t.Page("History");
        var img = t.Ws.Assets.Import(Bytes("revision"), "history.png");
        var block = Ops.CreateBlock(BlockTypes.Image, page, "V", props: new JsonObject { ["src"] = img.Reference });
        t.Editor.Commit(block);
        t.Editor.Commit(new RemoveBlock(block.Block.Id));
        Assert.Equal(0, t.Ws.Assets.CollectGarbage());
        Assert.NotNull(t.Ws.Assets.Get(img.Hash));
        t.Editor.Commit(new DeleteBlock(page));
        t.Ws.Trash.Purge(page);
        Assert.Null(t.Ws.Assets.Get(img.Hash));
    }

    [Fact]
    public void AssetOnlyInSnapshot_IsKept_UntilPagePurged()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var img = t.Ws.Assets.Import(Bytes("img"), "a.png");
        var block = Ops.CreateBlock(BlockTypes.Image, page, "V", props: new JsonObject { ["src"] = img.Reference });
        t.Editor.Commit(block);
        t.Ws.Snapshots.Take(page, "manual");
        t.Editor.Commit(new RemoveBlock(block.Block.Id));

        Assert.Equal(0, t.Ws.Assets.CollectGarbage());

        t.Editor.Commit(new DeleteBlock(page));
        t.Ws.Trash.Purge(page); // purge runs GC; snapshots cascade away with the page
        Assert.Null(t.Ws.Assets.Get(img.Hash));
    }
}

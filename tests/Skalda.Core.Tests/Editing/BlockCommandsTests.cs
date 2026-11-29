using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Editing;

public class BlockCommandsTests
{
    private static (TestVault T, BlockCommands C, string Page) Setup()
    {
        var t = new TestVault();
        return (t, new BlockCommands(t.Ws), t.Page("Doc"));
    }

    private static string Add(TestVault t, string parent, string type, string text, string props = "{}")
    {
        var op = Ops.CreateBlock(type, parent, t.Ws.Blocks.KeyAtEnd(parent), RichText.Plain(text), System.Text.Json.Nodes.JsonNode.Parse(props)!.AsObject());
        t.Editor.Commit(op);
        return op.Block.Id;
    }

    private static List<string> Texts(TestVault t, string parent) => t.Ws.Blocks.GetChildren(parent).Select(b => b.Content.PlainText).ToList();

    [Fact]
    public void Split_InMiddle_AtEnd_AtStart()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Heading1, "HelloWorld");

        var (ops, focus) = c.Split(a, RichText.Plain("HelloWorld"), 5);
        t.Editor.Commit(ops);
        Assert.Equal(["Hello", "World"], Texts(t, page));
        Assert.Equal(BlockTypes.Paragraph, t.Ws.Blocks.Get(focus)!.Type); // headings don't continue

        var (ops2, focus2) = c.Split(focus, RichText.Plain("World"), 5);
        t.Editor.Commit(ops2);
        Assert.Equal(["Hello", "World", ""], Texts(t, page));

        var (ops3, focus3) = c.Split(a, RichText.Plain("Hello"), 0);
        t.Editor.Commit(ops3);
        Assert.Equal(["", "Hello", "World", ""], Texts(t, page));
        Assert.Equal(a, focus3); // caret stays in the moved-down text
        t.Editor.Undo();
        Assert.Equal(["Hello", "World", ""], Texts(t, page));
    }

    [Fact]
    public void Split_ListsContinue_TodosUnchecked_OpenTogglesGetAChild()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var todo = Add(t, page, BlockTypes.Todo, "done", """{"checked":true,"color":"red"}""");
        var (ops, next) = c.Split(todo, RichText.Plain("done"), 4);
        t.Editor.Commit(ops);
        var nb = t.Ws.Blocks.Get(next)!;
        Assert.Equal(BlockTypes.Todo, nb.Type);
        Assert.False(nb.Props["checked"]!.GetValue<bool>());
        Assert.Equal("red", nb.Props["color"]!.GetValue<string>());

        var toggle = Add(t, page, BlockTypes.Toggle, "Details");
        var (ops2, child) = c.Split(toggle, RichText.Plain("Details"), 7, toggleOpen: true);
        t.Editor.Commit(ops2);
        Assert.Equal(toggle, t.Ws.Blocks.Get(child)!.ParentId);
    }

    [Fact]
    public void Merge_JoinsTextAndAdoptsChildren()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Paragraph, "Hello ");
        var b = Add(t, page, BlockTypes.Bulleted, "world");
        var kid = Add(t, b, BlockTypes.Paragraph, "kid");

        var (ops, caret) = c.Merge(b, RichText.Plain("world"), a, RichText.Plain("Hello "));
        t.Editor.Commit(ops);
        Assert.Equal(6, caret);
        Assert.Equal(["Hello world"], Texts(t, page));
        Assert.Equal(a, t.Ws.Blocks.Get(kid)!.ParentId);
        t.Editor.Undo();
        Assert.Equal(["Hello ", "world"], Texts(t, page));
        Assert.Equal(b, t.Ws.Blocks.Get(kid)!.ParentId);
    }

    [Fact]
    public void IndentOutdent()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Bulleted, "a");
        var b = Add(t, page, BlockTypes.Bulleted, "b");
        var d = Add(t, page, BlockTypes.Divider, "");
        var e = Add(t, page, BlockTypes.Paragraph, "e");

        Assert.Null(c.Indent(a));                      // first block
        t.Editor.Commit(c.Indent(b)!);
        Assert.Equal(a, t.Ws.Blocks.Get(b)!.ParentId);
        Assert.Null(c.Indent(e));                      // previous sibling is a divider
        Assert.Null(c.Outdent(a));                     // already top level

        t.Editor.Commit(c.Outdent(b)!);
        Assert.Equal(page, t.Ws.Blocks.Get(b)!.ParentId);
        Assert.Equal(["a", "b", "", "e"], Texts(t, page));
        Assert.NotNull(d);
    }

    [Fact]
    public void TurnInto_TextTypesAndPage()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Paragraph, "Plan", """{"color":"blue"}""");
        var kid = Add(t, a, BlockTypes.Paragraph, "step");

        var (ops, id) = c.TurnInto(a, BlockTypes.Todo);
        t.Editor.Commit(ops);
        var todo = t.Ws.Blocks.Get(id)!;
        Assert.Equal((BlockTypes.Todo, "blue", false), (todo.Type, todo.Props["color"]!.GetValue<string>(), todo.Props["checked"]!.GetValue<bool>()));

        var (ops2, pageId) = c.TurnInto(a, BlockTypes.Page);
        t.Editor.Commit(ops2);
        Assert.Equal("Plan", t.Ws.Blocks.GetTitle(pageId));
        Assert.Equal(pageId, t.Ws.Blocks.Get(kid)!.ParentId);
        Assert.Equal(pageId, t.Ws.Blocks.Get(kid)!.PageId);
        Assert.Null(t.Ws.Blocks.Get(a, includeDeleted: true));
        t.Editor.Undo();
        Assert.Equal(a, t.Ws.Blocks.Get(kid)!.ParentId);

        var div = Add(t, page, BlockTypes.Divider, "");
        Assert.Throws<InvalidOperationException>(() => c.TurnInto(div, BlockTypes.Paragraph));
    }

    [Fact]
    public void Duplicate_CopiesSubtreesAfterTheLastBlock()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Toggle, "A");
        Add(t, a, BlockTypes.Paragraph, "inside");
        var b = Add(t, page, BlockTypes.Paragraph, "B");
        var z = Add(t, page, BlockTypes.Paragraph, "Z");
        var sub = t.Page("Sub", page);

        var (ops, ids) = c.Duplicate([b, a, a]);
        t.Editor.Commit(ops);
        Assert.Equal(["A", "B", "A", "B", "Z", ""], Texts(t, page));
        Assert.Equal("inside", t.Ws.Blocks.GetChildren(ids[0]).Single().Content.PlainText);

        var (ops2, ids2) = c.Duplicate([sub]);
        t.Editor.Commit(ops2);
        Assert.Equal("Sub", t.Ws.Blocks.GetTitle(ids2[0]));
        Assert.NotNull(z);
    }

    [Fact]
    public void Move_BeforeAfterInside_AndRejectsCycles()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Paragraph, "a");
        var b = Add(t, page, BlockTypes.Paragraph, "b");
        var x = Add(t, page, BlockTypes.Toggle, "x");
        var y = Add(t, x, BlockTypes.Paragraph, "y");

        t.Editor.Commit(c.Move([x, a], b, Placement.After)!);
        Assert.Equal(["b", "a", "x"], Texts(t, page)); // document order kept: a before x

        t.Editor.Commit(c.Move([b], x, Placement.Inside)!);
        Assert.Equal(["y", "b"], Texts(t, x));
        Assert.Null(c.Move([x], y, Placement.After)); // into own subtree
        Assert.Null(c.Move([a], a, Placement.Before));

        t.Editor.Commit(c.MoveByOne(x, -1)!);
        Assert.Equal(["x", "a"], Texts(t, page));
        Assert.Null(c.MoveByOne(x, -1));
    }

    [Fact]
    public void DeleteRoots_AndInsertPastedBlocks()
    {
        var (t, c, page) = Setup();
        using var _ = t;
        var a = Add(t, page, BlockTypes.Toggle, "a");
        var inner = Add(t, a, BlockTypes.Paragraph, "inner");
        var b = Add(t, page, BlockTypes.Paragraph, "b");

        var del = c.Delete([inner, a]);
        Assert.Single(del); // inner is part of a's subtree
        t.Editor.Commit(del);
        Assert.Equal(["b"], Texts(t, page));

        var (ops, ids) = c.InsertAfter(page, b, PlainTextBlocks.Parse("- one\n  - two\nthree"));
        t.Editor.Commit(ops);
        Assert.Equal(["b", "one", "three"], Texts(t, page));
        Assert.Equal("two", t.Ws.Blocks.GetChildren(ids[0]).Single().Content.PlainText);
    }

    [Fact]
    public void CopyAsMarkdown()
    {
        var (t, _, page) = Setup();
        using var __ = t;
        Add(t, page, BlockTypes.Heading2, "Plan");
        Add(t, page, BlockTypes.Numbered, "one");
        Add(t, page, BlockTypes.Numbered, "two");
        Add(t, page, BlockTypes.Todo, "ship", """{"checked":true}""");
        var md = PlainTextBlocks.ToMarkdown(t.Ws.Blocks.GetChildren(page).Select(b => (b, 0, (string?)null)));
        Assert.Equal("## Plan\n1. one\n2. two\n- [x] ship", md);
        // copy → paste round-trips the structure
        Assert.Equal([BlockTypes.Heading2, BlockTypes.Numbered, BlockTypes.Numbered, BlockTypes.Todo], PlainTextBlocks.Parse(md).Select(b => b.Type));
    }
}

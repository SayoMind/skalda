using System.IO.Compression;
using System.Text;

namespace Skalda.Core.Tests.NotionCompat;

/// <summary>Builds exports laid out exactly like Notion's "Markdown &amp; CSV" and "HTML" downloads.</summary>
public static class NotionFixtures
{
    public const string HomeId = "1a2b3c4d5e6f708192a3b4c5d6e7f801";
    public const string SubId = "2a2b3c4d5e6f708192a3b4c5d6e7f802";
    public const string DbId = "3a2b3c4d5e6f708192a3b4c5d6e7f803";
    public const string Row1Id = "4a2b3c4d5e6f708192a3b4c5d6e7f804";
    public const string Row2Id = "5a2b3c4d5e6f708192a3b4c5d6e7f805";

    public static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];

    private static void Write(string root, string rel, string text)
    {
        var p = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text, new UTF8Encoding(false));
    }

    /// <summary>A Markdown &amp; CSV export folder: Home (with subpage, inline database, image) and its content.</summary>
    public static string MarkdownExport(string dir)
    {
        var home = $"Home {HomeId}";
        Write(dir, $"{home}.md", $$"""
            # Home

            Welcome to **Skalda** and *friends*, with `code`, ~~old~~ and [a link](https://example.org).
            Second line of the same paragraph.

            See also [Sub page](Home%20{{HomeId}}/Sub%20page%20{{SubId}}.md) inline, and $E=mc^2$.

            ## Lists

            - Fruit
                - Apple
                - Pear
            - Vegetables

            1. First
            2. Second

            - [ ] Open task
            - [x] Done task

            > A wise quote

            <aside>
            💡 Remember the **milk**

            </aside>

            ```python
            print("hi")

            x = 1
            ```

            $$
            \int_0^1 x\,dx
            $$

            ---

            | Name | Qty |
            | --- | --- |
            | Apples | 3 |
            | Pears \| plums | 5 |

            ![photo.png](Home%20{{HomeId}}/photo.png)

            [Tasks](Home%20{{HomeId}}/Tasks%20{{DbId}}.csv)

            [Sub page](Home%20{{HomeId}}/Sub%20page%20{{SubId}}.md)

            https://skalda.app

            Escaped \*stars\* and a \[bracket\].
            """);
        Directory.CreateDirectory(Path.Combine(dir, home));
        File.WriteAllBytes(Path.Combine(dir, home, "photo.png"), Png);
        Write(dir, $"{home}/Sub page {SubId}.md", "# Sub page\n\nNested content.\n");

        // database: the plain csv is a filtered view, _all.csv has every row
        Write(dir, $"{home}/Tasks {DbId}.csv", "Name,Status\nWrite docs,In progress\n");
        Write(dir, $"{home}/Tasks {DbId}_all.csv",
            "﻿Name,Status,Priority,Tags,Points,Due,Done,Website\n" +
            "Write docs,In progress,High,\"docs, ui\",3,\"January 5, 2026 → January 8, 2026\",No,https://a.example\n" +
            "Ship it,Done,Low,docs,8,\"February 1, 2026 3:00 PM\",Yes,\n" +
            "\"Quoted, title\",Not started,High,ui,1.5,,No,\n");
        Write(dir, $"{home}/Tasks {DbId}/Write docs {Row1Id}.md",
            "# Write docs\n\nStatus: In progress\nPriority: High\nTags: docs, ui\n\nRow body text.\n\n- [ ] subtask\n");
        Write(dir, $"{home}/Tasks {DbId}/Ship it {Row2Id}.md", "# Ship it\n\nStatus: Done\n\nShipped!\n");
        return dir;
    }

    /// <summary>The Markdown export zipped the way Notion delivers it (a zip inside the downloaded zip).</summary>
    public static string MarkdownZip(string work)
    {
        var folder = MarkdownExport(Path.Combine(work, "export"));
        var inner = Path.Combine(work, "Export-abc-Part-1.zip");
        ZipFile.CreateFromDirectory(folder, inner);
        var outer = Path.Combine(work, "Export-abc.zip");
        using (var zip = ZipFile.Open(outer, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(inner, "Export-abc-Part-1.zip");
        return outer;
    }

    /// <summary>An HTML export: a page with typical Notion markup and a database table with row pages.</summary>
    public static string HtmlExport(string dir)
    {
        var home = $"Home {HomeId}";
        Write(dir, $"{home}.html", $$"""
            <html><head><meta charset="utf-8"/><title>Home</title><style>body{}</style></head><body>
            <article id="x" class="page sans"><header><div class="page-header-icon undefined"><span class="icon">🏠</span></div>
            <h1 class="page-title">Home</h1><p class="page-description"></p></header>
            <div class="page-body">
            <h2 id="a">Section &amp; more</h2>
            <p id="b">Plain <strong>bold</strong> <em>it</em> <code>c</code> <del>s</del> <mark class="highlight-red">red</mark>
            <a href="https://example.org">web</a> <a href="Home%20{{HomeId}}/Sub%20page%20{{SubId}}.html">Sub page</a></p>
            <ul id="c" class="bulleted-list"><li style="list-style-type:disc">One<ul class="bulleted-list"><li>Nested</li></ul></li></ul>
            <ul class="bulleted-list"><li style="list-style-type:disc">Two</li></ul>
            <ol type="1" class="numbered-list" start="1"><li>Step</li></ol>
            <ul class="to-do-list"><li><div class="checkbox checkbox-on"></div> <span class="to-do-children-checked">Done thing</span></li></ul>
            <ul class="toggle"><li><details open=""><summary>Toggle title</summary><p>Hidden text</p></details></li></ul>
            <blockquote>Quote here</blockquote>
            <figure class="callout" style="white-space:pre-wrap;display:flex"><div style="font-size:1.5em"><span class="icon">⚠️</span></div><div style="width:100%">Careful now</div></figure>
            <pre id="d" class="code"><code class="language-JavaScript">let a = 1;
            let b = 2;</code></pre>
            <hr id="e"/>
            <figure id="f" class="image"><a href="Home%20{{HomeId}}/photo.png"><img style="width:240px" src="Home%20{{HomeId}}/photo.png"/></a><figcaption>A photo</figcaption></figure>
            <figure id="g" class="equation"><style></style><div class="equation-container"><span class="katex"><math><semantics><annotation encoding="application/x-tex">a^2+b^2</annotation></semantics></math></span></div></figure>
            <figure class="link-to-page"><a href="Home%20{{HomeId}}/Sub%20page%20{{SubId}}.html"><span class="icon">📄</span>Sub page</a></figure>
            <table class="simple-table"><tbody><tr><td>x</td><td>y</td></tr><tr><td>1</td><td>2</td></tr></tbody></table>
            <div class="collection-content"><h4 class="collection-title">Tasks</h4>
            <table class="collection-content"><thead><tr><th>Name</th><th>Status</th><th>Points</th></tr></thead><tbody>
            <tr id="r1"><td class="cell-title"><a href="Home%20{{HomeId}}/Write%20docs%20{{Row1Id}}.html">Write docs</a></td><td>Done</td><td>3</td></tr>
            <tr id="r2"><td class="cell-title"><a href="Home%20{{HomeId}}/Ship%20it%20{{Row2Id}}.html">Ship it</a></td><td>Not started</td><td>5</td></tr>
            </tbody></table></div>
            </div></article></body></html>
            """);
        Directory.CreateDirectory(Path.Combine(dir, home));
        File.WriteAllBytes(Path.Combine(dir, home, "photo.png"), Png);
        Write(dir, $"{home}/Sub page {SubId}.html",
            "<html><head><title>Sub page</title></head><body><article><header><h1 class=\"page-title\">Sub page</h1></header><div class=\"page-body\"><p>Sub text</p></div></article></body></html>");
        Write(dir, $"{home}/Write docs {Row1Id}.html",
            "<html><body><article><header><h1 class=\"page-title\">Write docs</h1></header><div class=\"page-body\"><p>Row content</p></div></article></body></html>");
        Write(dir, $"{home}/Ship it {Row2Id}.html",
            "<html><body><article><header><h1 class=\"page-title\">Ship it</h1></header><div class=\"page-body\"></div></article></body></html>");
        return dir;
    }
}

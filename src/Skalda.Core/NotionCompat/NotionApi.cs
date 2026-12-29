using System.Globalization;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.Core.NotionCompat;

/// <summary>
/// Maps Notion API JSON (as returned by api.notion.com/v1 and its block children endpoints) to Skalda and back:
/// rich text with annotations, mentions and equations; blocks; database property schemas; page property values.
/// <see cref="Import"/> reads a saved API response — a page object with "children", a block list
/// ({"object":"list","results":[…]}), or a database object with "rows" — and <see cref="ExportPage"/> /
/// <see cref="ExportDatabase"/> write the same shapes.
/// </summary>
public static class NotionApi
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ================================================================== rich text

    public static RichText FromRichText(JsonNode? node)
    {
        if (node is not JsonArray arr) return RichText.Empty;
        var spans = new List<TextSpan>();
        foreach (var o in arr.OfType<JsonObject>())
        {
            var a = o["annotations"] as JsonObject;
            var color = a?["color"]?.GetValue<string>();
            var marks = new Marks(
                Bold: Bool(a, "bold"), Italic: Bool(a, "italic"), Underline: Bool(a, "underline"), Strike: Bool(a, "strikethrough"), Code: Bool(a, "code"),
                Color: color is null or "default" || color.EndsWith("_background", StringComparison.Ordinal) ? null : color,
                Bg: color is not null && color.EndsWith("_background", StringComparison.Ordinal) ? color[..^11] : null,
                Link: o["href"]?.GetValue<string>() is { } href && o["type"]?.GetValue<string>() == "text" ? href : null);
            var plain = o["plain_text"]?.GetValue<string>() ?? o["text"]?["content"]?.GetValue<string>() ?? "";
            switch (o["type"]?.GetValue<string>())
            {
                case "equation":
                    var expr = o["equation"]?["expression"]?.GetValue<string>() ?? plain;
                    spans.Add(new TextSpan(expr, marks, Equation: expr));
                    break;
                case "mention":
                    var m = o["mention"] as JsonObject;
                    var mtype = m?["type"]?.GetValue<string>();
                    if (mtype is "page" or "database" && m?[mtype]?["id"]?.GetValue<string>() is { } pid)
                        spans.Add(new TextSpan(plain, marks with { Link = null }, Mention: NormalizeId(pid)));
                    else if (mtype == "date" && m?["date"]?["start"]?.GetValue<string>() is { } start)
                        spans.Add(new TextSpan(plain, marks with { Link = null }, Date: start));
                    else spans.Add(new TextSpan(plain, marks));
                    break;
                default:
                    spans.Add(new TextSpan(o["text"]?["content"]?.GetValue<string>() ?? plain,
                        marks with { Link = o["text"]?["link"]?["url"]?.GetValue<string>() ?? marks.Link }));
                    break;
            }
        }
        return RichText.From(spans);
    }

    public static JsonArray ToRichText(RichText rt)
    {
        var arr = new JsonArray();
        foreach (var s in rt.Spans)
        {
            var m = s.EffectiveMarks;
            var ann = new JsonObject
            {
                ["bold"] = m.Bold, ["italic"] = m.Italic, ["strikethrough"] = m.Strike, ["underline"] = m.Underline, ["code"] = m.Code,
                ["color"] = m.Color ?? (m.Bg is not null ? m.Bg + "_background" : "default"),
            };
            JsonObject o;
            if (s.Equation is not null)
                o = new JsonObject { ["type"] = "equation", ["equation"] = new JsonObject { ["expression"] = s.Equation } };
            else if (s.Mention is not null)
                o = new JsonObject { ["type"] = "mention", ["mention"] = new JsonObject { ["type"] = "page", ["page"] = new JsonObject { ["id"] = DashedId(s.Mention) } } };
            else if (s.Date is not null)
                o = new JsonObject { ["type"] = "mention", ["mention"] = new JsonObject { ["type"] = "date", ["date"] = new JsonObject { ["start"] = s.Date, ["end"] = null } } };
            else
                o = new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = new JsonObject { ["content"] = s.Text, ["link"] = m.Link is null ? null : new JsonObject { ["url"] = m.Link } },
                };
            o["annotations"] = ann;
            o["plain_text"] = s.Text;
            o["href"] = m.Link;
            arr.Add(o);
        }
        return arr;
    }

    private static bool Bool(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Notion ids are dashed UUIDs; Skalda ids are the same 32 hex digits without dashes.</summary>
    public static string NormalizeId(string id) => id.Replace("-", "").ToLowerInvariant();

    public static string DashedId(string id) =>
        id.Length == 32 ? $"{id[..8]}-{id[8..12]}-{id[12..16]}-{id[16..20]}-{id[20..]}" : id;

    // ================================================================== blocks

    /// <summary>Converts API block objects (with nested "children") into import blocks.</summary>
    public static List<ImportBlock> FromBlocks(JsonNode? blocks)
    {
        var result = new List<ImportBlock>();
        foreach (var o in (blocks as JsonArray ?? []).OfType<JsonObject>())
            if (FromBlock(o) is { } b) result.Add(b);
        return result;
    }

    private static ImportBlock? FromBlock(JsonObject o)
    {
        var type = o["type"]?.GetValue<string>() ?? "";
        var data = o[type] as JsonObject ?? [];
        var text = FromRichText(data["rich_text"] ?? data["text"]);
        var color = data["color"]?.GetValue<string>();
        ImportBlock? b = type switch
        {
            "paragraph" => new ImportBlock(BlockTypes.Paragraph, text),
            "heading_1" or "heading_2" or "heading_3" => new ImportBlock(
                (data["is_toggleable"]?.GetValue<bool>() == true ? "toggle_" : "") + type, text),
            "bulleted_list_item" => new ImportBlock(BlockTypes.Bulleted, text),
            "numbered_list_item" => new ImportBlock(BlockTypes.Numbered, text),
            "to_do" => new ImportBlock(BlockTypes.Todo, text, new JsonObject { ["checked"] = data["checked"]?.GetValue<bool>() == true }),
            "toggle" => new ImportBlock(BlockTypes.Toggle, text),
            "quote" => new ImportBlock(BlockTypes.Quote, text),
            "callout" => new ImportBlock(BlockTypes.Callout, text, new JsonObject { ["icon"] = data["icon"]?["emoji"]?.GetValue<string>() ?? "💡" }),
            "code" => new ImportBlock(BlockTypes.Code, RichText.Plain(text.PlainText), new JsonObject { ["language"] = data["language"]?.GetValue<string>() ?? "plain" }),
            "divider" => new ImportBlock(BlockTypes.Divider),
            "equation" => new ImportBlock(BlockTypes.Equation, null, new JsonObject { ["expression"] = data["expression"]?.GetValue<string>() ?? "" }),
            "table_of_contents" => new ImportBlock(BlockTypes.Toc),
            "bookmark" or "embed" or "link_preview" => new ImportBlock(BlockTypes.Bookmark, null, new JsonObject
            {
                ["url"] = data["url"]?.GetValue<string>() ?? "",
                ["caption"] = FromRichText(data["caption"]).PlainText,
            }),
            "image" or "file" or "pdf" or "video" or "audio" => new ImportBlock(BlockTypes.Bookmark, null, new JsonObject
            {
                // remote files cannot be downloaded offline: keep the link
                ["url"] = data["external"]?["url"]?.GetValue<string>() ?? data["file"]?["url"]?.GetValue<string>() ?? "",
                ["caption"] = FromRichText(data["caption"]).PlainText,
            }),
            "column_list" => new ImportBlock(BlockTypes.ColumnList),
            "column" => new ImportBlock(BlockTypes.Column, null, new JsonObject { ["ratio"] = data["width_ratio"]?.GetValue<double>() ?? 0.5 }),
            "synced_block" => new ImportBlock(BlockTypes.SyncedSource),
            "table" => new ImportBlock(BlockTypes.Table, null, new JsonObject
            {
                ["columns"] = data["table_width"]?.GetValue<int>() ?? 2,
                ["header_row"] = data["has_column_header"]?.GetValue<bool>() == true,
            }),
            "table_row" => new ImportBlock(BlockTypes.TableRow, null, new JsonObject
            {
                ["cells"] = new JsonArray((data["cells"] as JsonArray ?? []).Select(c => (JsonNode)JsonValue.Create(FromRichText(c).PlainText)).ToArray()),
            }),
            "child_page" => new ImportBlock(BlockTypes.Page, RichText.Plain(data["title"]?.GetValue<string>() ?? "")),
            "link_to_page" when (data["page_id"] ?? data["database_id"])?.GetValue<string>() is { } linkedId
                => new ImportBlock(BlockTypes.LinkToPage, null, new JsonObject { ["page"] = NormalizeId(linkedId) }),
            "child_database" => new ImportBlock(BlockTypes.Database, RichText.Plain(data["title"]?.GetValue<string>() ?? "")),
            _ => text.IsEmpty ? null : new ImportBlock(BlockTypes.Paragraph, text),
        };
        if (b is null) return null;
        if (color is not null && color != "default") b.Props["color"] = color;
        b.Children.AddRange(FromBlocks(o["children"] ?? data["children"]));
        return b;
    }

    /// <summary>API block objects for the content of a page (children nested inline).</summary>
    public static JsonArray ToBlocks(Workspace ws, string parentId)
    {
        var arr = new JsonArray();
        foreach (var b in ws.Blocks.GetChildren(parentId)) arr.Add(ToBlock(ws, b));
        return arr;
    }

    public static JsonObject ToBlock(Workspace ws, Block b)
    {
        var p = b.Props;
        var rt = ToRichText(b.Content);
        var color = p["color"]?.GetValue<string>() ?? "default";
        (string Type, JsonObject Data) x = b.Type switch
        {
            BlockTypes.Heading1 or BlockTypes.Heading2 or BlockTypes.Heading3 => (b.Type, new JsonObject { ["rich_text"] = rt, ["color"] = color, ["is_toggleable"] = false }),
            BlockTypes.ToggleHeading1 or BlockTypes.ToggleHeading2 or BlockTypes.ToggleHeading3 => (b.Type["toggle_".Length..], new JsonObject { ["rich_text"] = rt, ["color"] = color, ["is_toggleable"] = true }),
            BlockTypes.Bulleted => ("bulleted_list_item", new JsonObject { ["rich_text"] = rt, ["color"] = color }),
            BlockTypes.Numbered => ("numbered_list_item", new JsonObject { ["rich_text"] = rt, ["color"] = color }),
            BlockTypes.Todo => ("to_do", new JsonObject { ["rich_text"] = rt, ["checked"] = p["checked"]?.GetValue<bool>() == true, ["color"] = color }),
            BlockTypes.Toggle => ("toggle", new JsonObject { ["rich_text"] = rt, ["color"] = color }),
            BlockTypes.Quote => ("quote", new JsonObject { ["rich_text"] = rt, ["color"] = color }),
            BlockTypes.Callout => ("callout", new JsonObject
            {
                ["rich_text"] = rt, ["color"] = color,
                ["icon"] = new JsonObject { ["type"] = "emoji", ["emoji"] = p["icon"]?.GetValue<string>() ?? "💡" },
            }),
            BlockTypes.Code => ("code", new JsonObject { ["rich_text"] = rt, ["language"] = p["language"]?.GetValue<string>() ?? "plain text", ["caption"] = new JsonArray() }),
            BlockTypes.Divider => ("divider", []),
            BlockTypes.Equation => ("equation", new JsonObject { ["expression"] = p["expression"]?.GetValue<string>() ?? "" }),
            BlockTypes.Toc => ("table_of_contents", new JsonObject { ["color"] = color }),
            BlockTypes.Bookmark => ("bookmark", new JsonObject { ["url"] = p["url"]?.GetValue<string>() ?? "", ["caption"] = ToRichText(RichText.Plain(p["caption"]?.GetValue<string>() ?? "")) }),
            BlockTypes.Image or BlockTypes.File => (b.Type, new JsonObject
            {
                ["type"] = "file",
                ["file"] = new JsonObject { ["url"] = p["src"]?.GetValue<string>() ?? "" }, // a Skalda asset reference
                ["name"] = p["name"]?.GetValue<string>() ?? "",
                ["caption"] = ToRichText(RichText.Plain(p["caption"]?.GetValue<string>() ?? "")),
            }),
            BlockTypes.ColumnList => ("column_list", []),
            BlockTypes.Column => ("column", new JsonObject { ["width_ratio"] = p["ratio"]?.GetValue<double>() ?? 0.5 }),
            BlockTypes.SyncedSource => ("synced_block", new JsonObject { ["synced_from"] = null }),
            BlockTypes.SyncedRef => ("synced_block", new JsonObject { ["synced_from"] = new JsonObject { ["block_id"] = DashedId(p["source"]?.GetValue<string>() ?? "") } }),
            BlockTypes.Table => ("table", new JsonObject
            {
                ["table_width"] = p["columns"]?.GetValue<int>() ?? 2,
                ["has_column_header"] = p["header_row"]?.GetValue<bool>() == true, ["has_row_header"] = false,
            }),
            BlockTypes.TableRow => ("table_row", new JsonObject
            {
                ["cells"] = new JsonArray(((p["cells"] as JsonArray) ?? []).Select(c => (JsonNode)ToRichText(RichText.Plain(c?.GetValue<string>() ?? ""))).ToArray()),
            }),
            BlockTypes.Page => ("child_page", new JsonObject { ["title"] = ws.Blocks.GetTitle(b.Id) }),
            BlockTypes.LinkToPage => ("link_to_page", new JsonObject { ["type"] = "page_id", ["page_id"] = DashedId(p["page"]?.GetValue<string>() ?? "") }),
            BlockTypes.Database => ("child_database", new JsonObject { ["title"] = ws.Blocks.GetTitle(b.Id) }),
            _ => ("paragraph", new JsonObject { ["rich_text"] = rt, ["color"] = color }),
        };
        var o = new JsonObject { ["object"] = "block", ["id"] = DashedId(b.Id), ["type"] = x.Type, [x.Type] = x.Data };
        var hasChildren = !b.IsPageLike && b.Type != BlockTypes.SyncedRef && ws.Blocks.GetChildren(b.Id).Count > 0;
        o["has_children"] = hasChildren;
        if (hasChildren) o["children"] = ToBlocks(ws, b.Id);
        return o;
    }

    // ================================================================== database schema and values

    /// <summary>The API property schema object for a Skalda property.</summary>
    public static JsonObject ToSchema(DbProperty p)
    {
        JsonArray Opts() => new(p.Options.Select(o => (JsonNode)new JsonObject { ["id"] = o.Id, ["name"] = o.Name, ["color"] = o.Color }).ToArray());
        var (type, cfg) = p.Type switch
        {
            PropertyTypes.Title => ("title", new JsonObject()),
            PropertyTypes.Text => ("rich_text", new JsonObject()),
            PropertyTypes.Number => ("number", new JsonObject { ["format"] = p.NumberFormat }),
            PropertyTypes.Select => ("select", new JsonObject { ["options"] = Opts() }),
            PropertyTypes.MultiSelect => ("multi_select", new JsonObject { ["options"] = Opts() }),
            PropertyTypes.Status => ("status", new JsonObject
            {
                ["options"] = Opts(),
                ["groups"] = new JsonArray(p.StatusGroups.Select(g => (JsonNode)new JsonObject
                {
                    ["id"] = g.Id, ["name"] = g.Name, ["color"] = g.Color,
                    ["option_ids"] = new JsonArray(p.Options.Where(o => o.Group == g.Id).Select(o => (JsonNode)JsonValue.Create(o.Id)).ToArray()),
                }).ToArray()),
            }),
            PropertyTypes.Date => ("date", new JsonObject()),
            PropertyTypes.Checkbox => ("checkbox", new JsonObject()),
            PropertyTypes.Url => ("url", new JsonObject()),
            PropertyTypes.Email => ("email", new JsonObject()),
            PropertyTypes.Phone => ("phone_number", new JsonObject()),
            PropertyTypes.Files => ("files", new JsonObject()),
            PropertyTypes.Relation => ("relation", new JsonObject
            {
                ["database_id"] = DashedId(p.Relation?.DatabaseId ?? ""),
                ["type"] = p.Relation?.SyncedPropertyId is null ? "single_property" : "dual_property",
            }),
            PropertyTypes.Rollup => ("rollup", new JsonObject
            {
                ["relation_property_id"] = p.Rollup?.RelationPropertyId, ["rollup_property_id"] = p.Rollup?.TargetPropertyId, ["function"] = p.Rollup?.Function,
            }),
            PropertyTypes.Formula => ("formula", new JsonObject { ["expression"] = p.FormulaExpression ?? "" }),
            PropertyTypes.CreatedTime => ("created_time", new JsonObject()),
            PropertyTypes.LastEditedTime => ("last_edited_time", new JsonObject()),
            _ => ("rich_text", new JsonObject()),
        };
        return new JsonObject { ["id"] = p.Id, ["name"] = p.Name, ["type"] = type, [type] = cfg };
    }

    /// <summary>Skalda property type and config for an API schema entry (rollups are skipped by callers).</summary>
    public static (string Type, JsonObject? Config) FromSchema(JsonObject schema)
    {
        var type = schema["type"]?.GetValue<string>() ?? "rich_text";
        var cfg = schema[type] as JsonObject ?? [];
        IEnumerable<SelectOption> Opts() => (cfg["options"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(o => new SelectOption(PropertyConfig.NewOptionId(), o["name"]?.GetValue<string>() ?? "", o["color"]?.GetValue<string>() ?? "default"));
        return type switch
        {
            "title" => (PropertyTypes.Title, null),
            "number" => (PropertyTypes.Number, PropertyConfig.Number(cfg["format"]?.GetValue<string>() ?? "number")),
            "select" => (PropertyTypes.Select, PropertyConfig.Options(Opts())),
            "multi_select" => (PropertyTypes.MultiSelect, PropertyConfig.Options(Opts())),
            "status" => (PropertyTypes.Status, StatusConfig(cfg)),
            "date" => (PropertyTypes.Date, null),
            "checkbox" => (PropertyTypes.Checkbox, null),
            "url" => (PropertyTypes.Url, null),
            "email" => (PropertyTypes.Email, null),
            "phone_number" => (PropertyTypes.Phone, null),
            "files" => (PropertyTypes.Files, null),
            "formula" => (PropertyTypes.Formula, PropertyConfig.Formula(cfg["expression"]?.GetValue<string>() ?? "")),
            "created_time" => (PropertyTypes.CreatedTime, null),
            "last_edited_time" => (PropertyTypes.LastEditedTime, null),
            _ => (PropertyTypes.Text, null), // rich_text, people, relation to unknown databases, rollup…
        };
    }

    private static JsonObject StatusConfig(JsonObject cfg)
    {
        var groupOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var g in (cfg["groups"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var gid = g["id"]?.GetValue<string>() is "to_do" or "in_progress" or "complete"
                ? g["id"]!.GetValue<string>()
                : (g["name"]?.GetValue<string>() ?? "").ToLowerInvariant() switch { "complete" => "complete", "in progress" => "in_progress", _ => "to_do" };
            foreach (var oid in (g["option_ids"] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>()) groupOf[oid] = gid;
        }
        var result = PropertyConfig.Status();
        var options = (cfg["options"] as JsonArray ?? []).OfType<JsonObject>().Select(o => new SelectOption(PropertyConfig.NewOptionId(),
            o["name"]?.GetValue<string>() ?? "", o["color"]?.GetValue<string>() ?? "default", groupOf.GetValueOrDefault(o["id"]?.GetValue<string>() ?? "", "to_do"))).ToList();
        if (options.Count > 0) result["options"] = PropertyConfig.OptionsArray(options);
        return result;
    }

    /// <summary>The API page-property value for a cell.</summary>
    public static JsonObject ToPropertyValue(Workspace ws, string pageId, DbProperty p)
    {
        var v = ws.Databases.GetValue(pageId, p.Id);
        var json = ws.Databases.GetValueJson(pageId, p.Id);
        JsonNode? value = p.Type switch
        {
            PropertyTypes.Title => ToRichText(RichText.Plain(ws.Blocks.GetTitle(pageId))),
            PropertyTypes.Text => ToRichText(RichText.FromJson(json)),
            PropertyTypes.Number => v is NumberValue n ? JsonValue.Create(n.Number) : null,
            PropertyTypes.Select or PropertyTypes.Status => v is TextValue t ? new JsonObject { ["name"] = t.Text } : null,
            PropertyTypes.MultiSelect => new JsonArray((v as ListValue)?.Items.Select(i => (JsonNode)new JsonObject { ["name"] = i.ToPlainString() }).ToArray() ?? []),
            PropertyTypes.Date => v is DateValue d ? new JsonObject { ["start"] = Iso(d.Start, d.HasTime), ["end"] = d.End is { } e ? Iso(e, d.HasTime) : null } : null,
            PropertyTypes.Checkbox => JsonValue.Create(v is BoolValue { Bool: true }),
            PropertyTypes.Url or PropertyTypes.Email or PropertyTypes.Phone => v is TextValue s ? JsonValue.Create(s.Text) : null,
            PropertyTypes.Relation => new JsonArray(Cells.RelationIds(json).Select(id => (JsonNode)new JsonObject { ["id"] = DashedId(id) }).ToArray()),
            PropertyTypes.Files => json is null ? new JsonArray() : (JsonNode.Parse(json) as JsonArray)!.DeepClone(),
            PropertyTypes.Formula => new JsonObject { ["type"] = "string", ["string"] = v is ErrorValue ? null : v.ToPlainString() },
            PropertyTypes.Rollup => new JsonObject { ["type"] = "string", ["string"] = v.ToPlainString() },
            PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime => v is DateValue dt ? JsonValue.Create(Iso(dt.Start, true)) : null,
            _ => null,
        };
        var apiType = ToSchema(p)["type"]!.GetValue<string>();
        return new JsonObject { ["id"] = p.Id, ["type"] = apiType, [apiType] = value };
    }

    private static string Iso(DateTime d, bool time) => time ? d.ToString("yyyy-MM-dd'T'HH:mm", Inv) : d.ToString("yyyy-MM-dd", Inv);

    /// <summary>Stored cell JSON for an API page-property value (null = empty or read-only).</summary>
    public static JsonNode? FromPropertyValue(DbProperty p, JsonObject value)
    {
        var type = value["type"]?.GetValue<string>() ?? "";
        var v = value[type];
        switch (p.Type)
        {
            case PropertyTypes.Text: return FromRichText(v) is { IsEmpty: false } rt ? Cells.Text(rt) : null;
            case PropertyTypes.Number: return v is JsonValue n && n.TryGetValue<double>(out var d) ? Cells.Number(d) : null;
            case PropertyTypes.Select:
            case PropertyTypes.Status:
                return v?["name"]?.GetValue<string>() is { } name && p.FindOption(name) is { } o ? Cells.Option(o.Id) : null;
            case PropertyTypes.MultiSelect:
            {
                var ids = (v as JsonArray ?? []).Select(x => x?["name"]?.GetValue<string>()).OfType<string>().Select(nm => p.FindOption(nm)?.Id).OfType<string>().ToArray();
                return ids.Length == 0 ? null : Cells.Options(ids);
            }
            case PropertyTypes.Date:
            {
                if (!DateValue.TryParse(v?["start"]?.GetValue<string>(), out var s, out var t)) return null;
                DateTime? e = DateValue.TryParse(v?["end"]?.GetValue<string>(), out var ed, out _) ? ed : null;
                return Cells.Date(s, e, t);
            }
            case PropertyTypes.Checkbox: return v is JsonValue b && b.TryGetValue<bool>(out var on) && on ? Cells.Checkbox(true) : null;
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone: return v is JsonValue sv && sv.TryGetValue<string>(out var str) && str.Length > 0 ? Cells.String(str) : null;
            case PropertyTypes.Relation:
            {
                var ids = (v as JsonArray ?? []).Select(x => x?["id"]?.GetValue<string>()).OfType<string>().Select(NormalizeId).ToArray();
                return ids.Length == 0 ? null : Cells.Relation(ids);
            }
            default: return null;
        }
    }

    // ================================================================== export / import of saved API JSON

    public static JsonObject ExportPage(Workspace ws, string pageId)
    {
        var meta = ws.Blocks.GetPageMeta(pageId) ?? PageMeta.Default;
        var page = new JsonObject
        {
            ["object"] = "page",
            ["id"] = DashedId(pageId),
            ["icon"] = meta.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? new JsonObject { ["type"] = "emoji", ["emoji"] = i } : null,
        };
        var props = new JsonObject();
        if (ws.Databases.GetDatabaseOfRow(pageId) is { } db)
        {
            page["parent"] = new JsonObject { ["type"] = "database_id", ["database_id"] = DashedId(db) };
            foreach (var p in ws.Databases.GetProperties(db)) props[p.Name] = ToPropertyValue(ws, pageId, p);
        }
        else props["title"] = new JsonObject { ["id"] = "title", ["type"] = "title", ["title"] = ToRichText(RichText.Plain(meta.Title)) };
        page["properties"] = props;
        page["children"] = ToBlocks(ws, pageId);
        return page;
    }

    public static JsonObject ExportDatabase(Workspace ws, string databaseId)
    {
        var props = new JsonObject();
        foreach (var p in ws.Databases.GetProperties(databaseId)) props[p.Name] = ToSchema(p);
        return new JsonObject
        {
            ["object"] = "database",
            ["id"] = DashedId(databaseId),
            ["title"] = ToRichText(RichText.Plain(ws.Blocks.GetTitle(databaseId))),
            ["properties"] = props,
            ["rows"] = new JsonArray(ws.Databases.GetRows(databaseId).Select(r => (JsonNode)ExportPage(ws, r.PageId)).ToArray()),
        };
    }

    /// <summary>Imports a saved API response (page with children, block list, or database with rows). One undo step.</summary>
    public static ImportResult Import(Workspace ws, Editor editor, string json, string? parentId = null)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Not a Notion API JSON object.");
        var counts = new int[4]; // pages, databases, rows, blocks
        var ids = editor.Group("Import", () =>
        {
            var key = FractionalIndex.Between(ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey, null);
            return root["object"]?.GetValue<string>() switch
            {
                "database" => [ImportDatabase(ws, editor, root, parentId, key, counts)],
                "list" => [ImportPage(ws, editor, new JsonObject { ["children"] = root["results"]?.DeepClone() }, parentId, key, counts, "Imported blocks")],
                _ => new List<string> { ImportPage(ws, editor, root, parentId, key, counts, null) },
            };
        });
        return new ImportResult(ids, counts[0], counts[1], counts[2], counts[3], 0, []);
    }

    private static string TitleOf(JsonObject page)
    {
        foreach (var (_, prop) in page["properties"] as JsonObject ?? [])
            if (prop?["type"]?.GetValue<string>() == "title") return FromRichText(prop["title"]).PlainText;
        return "";
    }

    private static string ImportPage(Workspace ws, Editor editor, JsonObject page, string? parentId, string key, int[] counts, string? title)
    {
        var id = Ids.New();
        var icon = page["icon"]?["emoji"]?.GetValue<string>();
        editor.Commit([Ops.CreatePage(parentId, key, title ?? TitleOf(page), icon, id)], "Import page");
        counts[0]++;
        WriteBlocks(ws, editor, FromBlocks(page["children"]), id, counts);
        return id;
    }

    private static string ImportDatabase(Workspace ws, Editor editor, JsonObject db, string? parentId, string key, int[] counts)
    {
        var info = ws.Databases.CreateDatabase(editor, parentId, key, FromRichText(db["title"]).PlainText);
        counts[1]++;
        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, schemaNode) in db["properties"] as JsonObject ?? [])
        {
            if (schemaNode is not JsonObject schema) continue;
            var (type, config) = FromSchema(schema);
            if (type == PropertyTypes.Title)
            {
                ws.Databases.RenameProperty(editor, info.TitlePropertyId, name);
                byName[name] = info.TitlePropertyId;
                continue;
            }
            byName[name] = ws.Databases.AddProperty(editor, info.DatabaseId, name, type, config);
        }
        var props = ws.Databases.GetProperties(info.DatabaseId).ToDictionary(p => p.Id);
        foreach (var row in (db["rows"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var values = new Dictionary<string, JsonNode?>();
            foreach (var (name, valueNode) in row["properties"] as JsonObject ?? [])
                if (byName.TryGetValue(name, out var pid) && valueNode is JsonObject value && props[pid].Type != PropertyTypes.Title
                    && FromPropertyValue(props[pid], value) is { } cell)
                    values[pid] = cell;
            var rowId = ws.Databases.CreateRow(editor, info.DatabaseId, TitleOf(row), values, useDefaultTemplate: false);
            counts[2]++;
            WriteBlocks(ws, editor, FromBlocks(row["children"]), rowId, counts);
        }
        return info.DatabaseId;
    }

    private static void WriteBlocks(Workspace ws, Editor editor, List<ImportBlock> blocks, string parentId, int[] counts)
    {
        var keys = FractionalIndex.Sequence(ws.Blocks.GetChildren(parentId).LastOrDefault()?.SortKey, null, blocks.Count);
        var ops = new List<Operation>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.Type is BlockTypes.Page or BlockTypes.Database)
            {
                if (ops.Count > 0) { editor.Commit(ops, "Import blocks"); ops = []; }
                if (b.Type == BlockTypes.Page)
                {
                    var child = Ops.CreatePage(parentId, keys[i], b.Content.PlainText);
                    editor.Commit([child], "Import page");
                    counts[0]++;
                    WriteBlocks(ws, editor, b.Children, child.Block.Id, counts);
                }
                else
                {
                    ws.Databases.CreateDatabase(editor, parentId, keys[i], b.Content.PlainText, inline: true);
                    counts[1]++;
                }
                continue;
            }
            Add(b, parentId, keys[i], ops, counts);
        }
        if (ops.Count > 0) editor.Commit(ops, "Import blocks");
    }

    private static void Add(ImportBlock b, string parentId, string key, List<Operation> ops, int[] counts)
    {
        var id = Ids.New();
        ops.Add(Ops.CreateBlock(BlockTypes.IsValid(b.Type) ? b.Type : BlockTypes.Paragraph, parentId, key, b.Content, b.Props, id));
        counts[3]++;
        var keys = FractionalIndex.Sequence(null, null, b.Children.Count);
        for (var i = 0; i < b.Children.Count; i++)
            if (b.Children[i].Type is not (BlockTypes.Page or BlockTypes.Database)) Add(b.Children[i], id, keys[i], ops, counts);
    }
}

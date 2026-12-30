using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.Databases;

// Undoable operations on database schema, values, views and templates. They are primitive: the
// DatabaseService composes them (e.g. two-way relation sync, value conversion on type change).

internal static class DbOpHelpers
{
    public static Block RequireDatabase(OpContext ctx, string id)
    {
        var b = ctx.Require(id);
        if (b.Type != BlockTypes.Database) throw new InvalidOperationException($"Block {id} is not a database.");
        return b;
    }

    public static DbProperty RequireProperty(OpContext ctx, string id) =>
        ctx.Workspace.Databases.GetProperty(id) ?? throw new InvalidOperationException($"Property {id} does not exist.");

    public static void ValidateConfig(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject) throw new ArgumentException("Config must be a JSON object.");
    }

    public static void Touch(OpContext ctx, string databaseId)
    {
        ctx.TouchedPages.Add(databaseId);
        ctx.Workspace.Databases.OnSchemaOrValuesChanged();
    }
}

/// <summary>Adds a property. Only one title property per database is allowed.</summary>
public sealed record AddProperty(DbProperty Property) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var p = Property;
        DbOpHelpers.RequireDatabase(ctx, p.DatabaseId);
        if (!PropertyTypes.IsValid(p.Type)) throw new ArgumentException($"Unknown property type '{p.Type}'.");
        if (string.IsNullOrWhiteSpace(p.Name)) throw new ArgumentException("Property name is required.");
        DbOpHelpers.ValidateConfig(p.ConfigJson);
        var dbs = ctx.Workspace.Databases;
        if (dbs.GetProperty(p.Id) is not null) throw new InvalidOperationException($"Property {p.Id} already exists.");
        if (p.Type == PropertyTypes.Title && dbs.GetProperties(p.DatabaseId).Any(x => x.Type == PropertyTypes.Title))
            throw new InvalidOperationException("A database has exactly one title property.");
        ctx.Workspace.Vault.Connection.Exec(
            "INSERT INTO db_properties(id, database_id, name, type, config, sort_key) VALUES (@id,@db,@n,@t,@c,@s)",
            ("@id", p.Id), ("@db", p.DatabaseId), ("@n", p.Name.Trim()), ("@t", p.Type), ("@c", p.ConfigJson), ("@s", p.SortKey));
        DbOpHelpers.Touch(ctx, p.DatabaseId);
        return new RemoveProperty(p.Id, AllowTitle: true); // undoing a database creation removes its title property too
    }
}

/// <summary>
/// Removes a property with its values. Users cannot remove the title property; only the inverse of adding it
/// (undo of a database creation) may, with <paramref name="AllowTitle"/>.
/// </summary>
public sealed record RemoveProperty(string Id, bool AllowTitle = false) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var p = DbOpHelpers.RequireProperty(ctx, Id);
        if (p.Type == PropertyTypes.Title && !AllowTitle) throw new InvalidOperationException("The title property cannot be removed.");
        var values = ctx.Workspace.Databases.GetStoredValues(Id);
        ctx.Workspace.Vault.Connection.Exec("DELETE FROM db_properties WHERE id=@id", ("@id", Id)); // values cascade
        DbOpHelpers.Touch(ctx, p.DatabaseId);
        foreach (var (pageId, _) in values) ctx.TouchedPages.Add(pageId);
        return new RestoreProperty(p, values);
    }
}

public sealed record RestoreProperty(DbProperty Property, IReadOnlyList<KeyValuePair<string, string>> Values) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        new AddProperty(Property).Apply(ctx);
        new ReplaceValues(Property.Id, Values).Apply(ctx);
        return new RemoveProperty(Property.Id, AllowTitle: true);
    }
}

/// <summary>
/// Renames, re-types, re-configures or reorders a property. Changing the type does not convert values;
/// <see cref="DatabaseService.ChangePropertyType"/> pairs it with <see cref="ReplaceValues"/>.
/// </summary>
public sealed record UpdateProperty(string Id, string? Name = null, string? Type = null, string? ConfigJson = null, string? SortKey = null) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var old = DbOpHelpers.RequireProperty(ctx, Id);
        if (Type is not null && Type != old.Type)
        {
            if (!PropertyTypes.IsValid(Type)) throw new ArgumentException($"Unknown property type '{Type}'.");
            if (Type == PropertyTypes.Title || old.Type == PropertyTypes.Title)
                throw new InvalidOperationException("The title property's type cannot be changed.");
        }
        if (Name is not null && string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("Property name is required.");
        if (ConfigJson is not null) DbOpHelpers.ValidateConfig(ConfigJson);
        if (SortKey is not null && !Ordering.FractionalIndex.IsValid(SortKey)) throw new ArgumentException("Invalid sort key.");

        ctx.Workspace.Vault.Connection.Exec(
            "UPDATE db_properties SET name=@n, type=@t, config=@c, sort_key=@s WHERE id=@id",
            ("@id", Id), ("@n", Name?.Trim() ?? old.Name), ("@t", Type ?? old.Type), ("@c", ConfigJson ?? old.ConfigJson), ("@s", SortKey ?? old.SortKey));
        DbOpHelpers.Touch(ctx, old.DatabaseId);
        return new UpdateProperty(Id,
            Name is null ? null : old.Name,
            Type is null ? null : old.Type,
            ConfigJson is null ? null : old.ConfigJson,
            SortKey is null ? null : old.SortKey);
    }
}

/// <summary>Sets (or clears, when <paramref name="ValueJson"/> is null) one stored cell of a row.</summary>
public sealed record SetValue(string PageId, string PropertyId, string? ValueJson) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var p = DbOpHelpers.RequireProperty(ctx, PropertyId);
        if (PropertyTypes.IsComputed(p.Type)) throw new InvalidOperationException($"'{p.Name}' is computed and cannot be set.");
        var row = ctx.Require(PageId);
        if (row.ParentId != p.DatabaseId || row.Type != BlockTypes.Page)
            throw new InvalidOperationException($"Page {PageId} is not a row of the property's database.");
        if (ValueJson is not null) Cells.Validate(p, JsonNode.Parse(ValueJson) ?? throw new ArgumentException("Value is null."));

        var c = ctx.Workspace.Vault.Connection;
        var old = c.Scalar("SELECT value FROM db_values WHERE page_id=@p AND property_id=@pr", ("@p", PageId), ("@pr", PropertyId)) as string;
        if (ValueJson is null)
            c.Exec("DELETE FROM db_values WHERE page_id=@p AND property_id=@pr", ("@p", PageId), ("@pr", PropertyId));
        else
            c.Exec("INSERT INTO db_values(page_id, property_id, value) VALUES (@p,@pr,@v) ON CONFLICT(page_id, property_id) DO UPDATE SET value=excluded.value",
                ("@p", PageId), ("@pr", PropertyId), ("@v", ValueJson));
        c.Exec("UPDATE blocks SET updated_at=@now WHERE id=@id", ("@now", ctx.Now), ("@id", PageId));
        ctx.TouchedPages.Add(PageId);
        DbOpHelpers.Touch(ctx, p.DatabaseId);
        return new SetValue(PageId, PropertyId, old);
    }
}

/// <summary>Replaces every stored value of a property (used by type conversion and its undo).</summary>
public sealed record ReplaceValues(string PropertyId, IReadOnlyList<KeyValuePair<string, string>> Values) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var p = DbOpHelpers.RequireProperty(ctx, PropertyId);
        var dbs = ctx.Workspace.Databases;
        var old = dbs.GetStoredValues(PropertyId);
        var c = ctx.Workspace.Vault.Connection;
        c.Exec("DELETE FROM db_values WHERE property_id=@pr", ("@pr", PropertyId));
        foreach (var (pageId, json) in Values)
            if (ctx.Store.Exists(pageId))
                c.Exec("INSERT INTO db_values(page_id, property_id, value) VALUES (@p,@pr,@v)", ("@p", pageId), ("@pr", PropertyId), ("@v", json));
        DbOpHelpers.Touch(ctx, p.DatabaseId);
        foreach (var (pageId, _) in old.Concat(Values)) ctx.TouchedPages.Add(pageId);
        return new ReplaceValues(PropertyId, old);
    }
}

public sealed record AddView(DbView View) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var v = View;
        DbOpHelpers.RequireDatabase(ctx, v.DatabaseId);
        if (!ViewTypes.All.Contains(v.Type)) throw new ArgumentException($"Unknown view type '{v.Type}'.");
        if (v.OwnerBlock is not null && ctx.Require(v.OwnerBlock).Type != BlockTypes.LinkedView)
            throw new InvalidOperationException("A view owner must be a linked_view block.");
        ViewConfig.Parse(v.ConfigJson);
        ctx.Workspace.Vault.Connection.Exec(
            "INSERT INTO db_views(id, database_id, owner_block, name, type, config, sort_key) VALUES (@id,@db,@o,@n,@t,@c,@s)",
            ("@id", v.Id), ("@db", v.DatabaseId), ("@o", v.OwnerBlock), ("@n", v.Name), ("@t", v.Type), ("@c", v.ConfigJson), ("@s", v.SortKey));
        DbOpHelpers.Touch(ctx, v.DatabaseId);
        return new RemoveView(v.Id);
    }
}

public sealed record RemoveView(string Id) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var v = ctx.Workspace.Databases.GetView(Id) ?? throw new InvalidOperationException($"View {Id} does not exist.");
        ctx.Workspace.Vault.Connection.Exec("DELETE FROM db_views WHERE id=@id", ("@id", Id));
        DbOpHelpers.Touch(ctx, v.DatabaseId);
        return new AddView(v);
    }
}

public sealed record UpdateView(string Id, string? Name = null, string? Type = null, string? ConfigJson = null, string? SortKey = null) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var old = ctx.Workspace.Databases.GetView(Id) ?? throw new InvalidOperationException($"View {Id} does not exist.");
        if (Type is not null && !ViewTypes.All.Contains(Type)) throw new ArgumentException($"Unknown view type '{Type}'.");
        if (ConfigJson is not null) ViewConfig.Parse(ConfigJson);
        ctx.Workspace.Vault.Connection.Exec("UPDATE db_views SET name=@n, type=@t, config=@c, sort_key=@s WHERE id=@id",
            ("@id", Id), ("@n", Name ?? old.Name), ("@t", Type ?? old.Type), ("@c", ConfigJson ?? old.ConfigJson), ("@s", SortKey ?? old.SortKey));
        DbOpHelpers.Touch(ctx, old.DatabaseId);
        return new UpdateView(Id, Name is null ? null : old.Name, Type is null ? null : old.Type,
            ConfigJson is null ? null : old.ConfigJson, SortKey is null ? null : old.SortKey);
    }
}

/// <summary>Adds a template. Setting <see cref="DbTemplate.IsDefault"/> clears the previous default.</summary>
public sealed record AddTemplate(DbTemplate Template) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var t = Template;
        DbOpHelpers.RequireDatabase(ctx, t.DatabaseId);
        _ = t.Payload; // validates JSON
        var c = ctx.Workspace.Vault.Connection;
        var previousDefault = t.IsDefault ? ctx.Workspace.Databases.GetTemplates(t.DatabaseId).FirstOrDefault(x => x.IsDefault) : null;
        if (previousDefault is not null) c.Exec("UPDATE db_templates SET is_default=0 WHERE id=@id", ("@id", previousDefault.Id));
        c.Exec("INSERT INTO db_templates(id, database_id, name, payload, is_default) VALUES (@id,@db,@n,@p,@d)",
            ("@id", t.Id), ("@db", t.DatabaseId), ("@n", t.Name), ("@p", t.PayloadJson), ("@d", t.IsDefault ? 1 : 0));
        DbOpHelpers.Touch(ctx, t.DatabaseId);
        Operation inverse = new RemoveTemplate(t.Id);
        return previousDefault is null ? inverse : new CompositeOp([inverse, new UpdateTemplate(previousDefault.Id, IsDefault: true)]);
    }
}

public sealed record RemoveTemplate(string Id) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var t = ctx.Workspace.Databases.GetTemplate(Id) ?? throw new InvalidOperationException($"Template {Id} does not exist.");
        ctx.Workspace.Vault.Connection.Exec("DELETE FROM db_templates WHERE id=@id", ("@id", Id));
        DbOpHelpers.Touch(ctx, t.DatabaseId);
        return new AddTemplate(t);
    }
}

public sealed record UpdateTemplate(string Id, string? Name = null, string? PayloadJson = null, bool? IsDefault = null) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var dbs = ctx.Workspace.Databases;
        var old = dbs.GetTemplate(Id) ?? throw new InvalidOperationException($"Template {Id} does not exist.");
        var inverse = new List<Operation>();
        var c = ctx.Workspace.Vault.Connection;
        if (IsDefault == true && !old.IsDefault && dbs.GetTemplates(old.DatabaseId).FirstOrDefault(x => x.IsDefault) is { } prev)
        {
            c.Exec("UPDATE db_templates SET is_default=0 WHERE id=@id", ("@id", prev.Id));
            inverse.Add(new UpdateTemplate(prev.Id, IsDefault: true));
        }
        var updated = old with { Name = Name ?? old.Name, PayloadJson = PayloadJson ?? old.PayloadJson, IsDefault = IsDefault ?? old.IsDefault };
        _ = updated.Payload;
        c.Exec("UPDATE db_templates SET name=@n, payload=@p, is_default=@d WHERE id=@id",
            ("@id", Id), ("@n", updated.Name), ("@p", updated.PayloadJson), ("@d", updated.IsDefault ? 1 : 0));
        DbOpHelpers.Touch(ctx, old.DatabaseId);
        inverse.Insert(0, new UpdateTemplate(Id, Name is null ? null : old.Name, PayloadJson is null ? null : old.PayloadJson, IsDefault is null ? null : old.IsDefault));
        return inverse.Count == 1 ? inverse[0] : new CompositeOp(inverse);
    }
}

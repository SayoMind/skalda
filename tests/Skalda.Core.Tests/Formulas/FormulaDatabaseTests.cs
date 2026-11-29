using Skalda.Core.Databases;
using Skalda.Core.Formulas;
using Skalda.Core.Tests.Databases;

namespace Skalda.Core.Tests.Formulas;

public class FormulaDatabaseTests
{
    [Fact]
    public void WorkspaceUsesTheFormulaEngineByDefault()
    {
        using var f = new DbFixture();
        Assert.IsType<FormulaEngine>(f.Db.FormulaEngine);
        var total = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Score", PropertyTypes.Formula,
            PropertyConfig.Formula("prop(\"Points\") * 10 + if(prop(\"Done\"), 1, 0)"));
        var label = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Label", PropertyTypes.Formula,
            PropertyConfig.Formula("prop(\"Name\") + \" (\" + prop(\"Priority\") + \", \" + prop(\"Tags\").join(\"/\") + \")\""));
        var overdue = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Overdue", PropertyTypes.Formula,
            PropertyConfig.Formula("not prop(\"Done\") and prop(\"Due\") < today()"));

        var a = f.Row("a", "High", 3, done: true, tags: ["ui", "core"], due: "2027-01-10");
        var b = f.Row("b", "Low", 7, due: "2027-01-10");
        f.Row("c", points: 1);

        Assert.Equal(Value.OfNumber(31), f.Db.GetValue(a, total));
        Assert.Equal(Value.OfText("a (High, ui/core)"), f.Db.GetValue(a, label));
        Assert.Equal(Value.OfBool(true), f.Db.GetValue(b, overdue));

        var sorted = f.Titles(new ViewConfig { Sorts = [new SortSpec(total, SortSpec.Descending)] });
        Assert.Equal(["b", "a", "c"], sorted);
        Assert.Equal(["b"], f.Titles(new ViewConfig { Filter = Filters.Where(overdue, FilterOps.Equals_, true) }));
    }

    [Fact]
    public void FormulasCanUseOtherFormulasAndRollups_CyclesAreErrors()
    {
        using var f = new DbFixture();
        var x = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "X", PropertyTypes.Formula, PropertyConfig.Formula("prop(\"Points\") + 1"));
        var y = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Y", PropertyTypes.Formula, PropertyConfig.Formula("prop(\"X\") * 2"));
        var r = f.Row("r", points: 4);
        Assert.Equal(Value.OfNumber(10), f.Db.GetValue(r, y));

        f.Db.UpdatePropertyConfig(f.T.Editor, x, PropertyConfig.Formula("prop(\"Y\") + 1"));
        var err = Assert.IsType<ErrorValue>(f.Db.GetValue(r, y));
        Assert.Contains("circular", err.Message);

        f.Db.UpdatePropertyConfig(f.T.Editor, x, PropertyConfig.Formula("prop(\"Points\") +"));
        Assert.Equal("Unexpected end of formula", Assert.IsType<ErrorValue>(f.Db.GetValue(r, x)).Message);
    }

    [Fact]
    public void FormulaOverRelation_UsesRelatedPages()
    {
        using var f = new DbFixture();
        var projects = f.Db.CreateDatabase(f.T.Editor, null, "W", "Projects");
        var (rel, _) = f.Db.AddRelation(f.T.Editor, f.Tasks.DatabaseId, "Project", projects.DatabaseId, twoWay: true);
        var names = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Projects", PropertyTypes.Formula,
            PropertyConfig.Formula("prop(\"Project\").map(current).join(\", \") + \" — \" + prop(\"Project\").length() + \" item(s)\""));
        var p1 = f.Db.CreateRow(f.T.Editor, projects.DatabaseId, "Skalda");
        var p2 = f.Db.CreateRow(f.T.Editor, projects.DatabaseId, "Site");
        var t = f.Row("t");
        f.Db.SetValue(f.T.Editor, t, rel, Cells.Relation(p1, p2));

        Assert.Equal(Value.OfText("Skalda, Site — 2 item(s)"), f.Db.GetValue(t, names));
    }

    [Fact]
    public void FormulaToText_ConvertsComputedValues()
    {
        using var f = new DbFixture();
        var fx = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Fx", PropertyTypes.Formula, PropertyConfig.Formula("\"#\" + prop(\"Points\")"));
        var r = f.Row("r", points: 5);
        f.Db.ChangePropertyType(f.T.Editor, fx, PropertyTypes.Text);
        Assert.Equal(Value.OfText("#5"), f.Db.GetValue(r, fx));
    }
}

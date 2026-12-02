[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(nameof(FormPanelTests))]
public class FormPanelTests
{
    [Test]
    public async Task TypingRaisesAChangeAndApplyDoesNotFightIt()
    {
        using var panel = new FormPanel();
        var screen = ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now);
        panel.Apply(screen.Form!);
        var text = Descendants(panel).OfType<TextBox>().First();
        // Whichever box the page puts first, rather than a field id that has to be kept in step
        // with the order of the options page.
        var first = screen.Form!.Fields.First(_ => _.Kind is FieldKind.Text or FieldKind.Password or FieldKind.Number);
        text.Text = "45";
        var changes = panel.DrainChanges()!;
        await Assert.That(changes.Count).IsEqualTo(1);
        await Assert.That(changes[0].Id).IsEqualTo(first.Id);
        await Assert.That(changes[0].Value).IsEqualTo("45");

        // A re-apply of the same values does not report a change.
        panel.Apply(screen.Form!);
        await Assert.That(panel.DrainChanges()).IsNull();
    }

    [Test]
    public async Task SelectsShowTheirValue()
    {
        using var panel = new FormPanel();
        var screen = ScreenBuilder.Build(Fixtures.ConnectionNew(), Fixtures.Now);
        panel.Apply(screen.Form!);
        var select = Descendants(panel).OfType<SelectControl>().First();
        await Assert.That(select.Value).IsEqualTo("AppVeyor");
        await Assert.That(select.Options.Count).IsEqualTo(ProviderDescriptors.All.Count);
    }

    [Test]
    public async Task ButtonsReportTheirField()
    {
        using var panel = new FormPanel();
        var screen = ScreenBuilder.Build(Fixtures.Filters(), Fixtures.Now);
        panel.Apply(screen.Form!);
        var add = Descendants(panel).OfType<FormsButton>().First(_ => _.Text == "Add filter");
        add.PerformClick();
        await Assert.That(panel.DrainClickedField()).IsEqualTo(FormFields.AddFilter);
        await Assert.That(panel.DrainClickedField()).IsNull();
    }

    /// <summary>
    /// The row itself, not a cross beside it: a connection row opens its editor, and the head drew
    /// the only click target as a remove button.
    /// </summary>
    [Test]
    public async Task ConnectionRowsReportTheirField()
    {
        using var panel = new FormPanel();
        var screen = ScreenBuilder.Build(Fixtures.Connections(), Fixtures.Now);
        panel.Apply(screen.Form!);
        var rows = Descendants(panel).OfType<EditRowLink>().ToList();
        await Assert.That(rows.Select(_ => _.Text)).IsEquivalentTo(["GitHub: GitHub Actions, ok", "Jenkins: Jenkins, ok", "Octopus: Octopus Deploy, ok"]);

        rows[1].PerformClick();
        await Assert.That(panel.DrainClickedField()).IsEqualTo(FormFields.Connection(Fixtures.Jenkins.Id));
    }

    /// <summary>
    /// Every line of the update page, though the lines about the MCP servers share an id. Keyed by
    /// id, all but the last of them were left empty, and each empty one still held its row.
    /// </summary>
    [Test]
    public async Task LinesSharingAnIdEachShowTheirOwn()
    {
        using var panel = new FormPanel();
        var form = ScreenBuilder.Build(Fixtures.Update(), Fixtures.Now).Form!;
        panel.Apply(form);
        // Past the version, the one field drawn with its label in front of its value.
        var shown = Descendants(panel).OfType<Label>().Select(_ => _.Text).Skip(1);
        var lines = form.Fields.Skip(1).Select(_ => _.Value);
        await Assert.That(shown).IsEquivalentTo(lines, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task ControlsAreRebuiltOnlyWhenFieldsChange()
    {
        using var panel = new FormPanel();
        var options = ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!;
        panel.Apply(options);
        var before = Descendants(panel).OfType<TextBox>().First();
        panel.Apply(options);
        var same = Descendants(panel).OfType<TextBox>().First();
        await Assert.That(same).IsSameReferenceAs(before);

        panel.Apply(ScreenBuilder.Build(Fixtures.Filters(), Fixtures.Now).Form!);
        var rebuilt = Descendants(panel).OfType<TextBox>().First();
        await Assert.That(rebuilt).IsNotSameReferenceAs(before);
    }

    [Test]
    public async Task AFormTallerThanItsPanelScrolls()
    {
        using var panel = new FormPanel();
        panel.Size = new(900, 200);
        panel.Apply(ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!);
        var bar = panel.Controls.OfType<PaletteScrollBar>().Single();
        var content = panel.Controls.OfType<Panel>().Single();
        var top = content.Top;
        await Assert.That(content.Right).IsLessThanOrEqualTo(bar.Left);

        bar.Wheel(-120);
        await Assert.That(content.Top).IsEqualTo(top - bar.Value);

        // The end of the page, with the same space under it as over it
        bar.Wheel(-120_000);
        await Assert.That(content.Bottom).IsEqualTo(panel.Height - top);

        // Another page opens at its top
        panel.Apply(ScreenBuilder.Build(Fixtures.ConnectionEdit(), Fixtures.Now).Form!);
        await Assert.That(content.Top).IsEqualTo(top);
    }

    // Sizing every field again for each step of the wheel made a step nineteen times AutoScroll's.
    [Test]
    public async Task ScrollingLaysOutNoFields()
    {
        using var panel = new FormPanel();
        panel.Size = new(900, 200);
        panel.Apply(ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!);
        var content = panel.Controls.OfType<Panel>().Single();
        var top = content.Top;
        var layouts = 0;
        content.Controls[0].Layout += (_, _) => layouts++;
        panel.Controls.OfType<PaletteScrollBar>().Single().Wheel(-120);
        await Assert.That(content.Top).IsLessThan(top);
        await Assert.That(layouts).IsEqualTo(0);
    }

    // A line and a page leave a field at the top, where the bar's own pixels cut one in half.
    [Test]
    public async Task ALineOrAPageStopsAtAField()
    {
        using var panel = new FormPanel();
        panel.Size = new(900, 200);
        panel.Apply(ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!);
        var bar = panel.Controls.OfType<PaletteScrollBar>().Single();
        var content = panel.Controls.OfType<Panel>().Single();
        var table = (TableLayoutPanel) content.Controls[0];
        var inset = content.Top;
        List<int> tops = [];
        var top = 0;
        foreach (var height in table.GetRowHeights())
        {
            tops.Add(top);
            top += height;
        }

        void Click(Point point)
        {
            Invoke(bar, "Press", point);
            Invoke(bar, "Release");
        }

        Click(new(5, bar.Height - 3));
        await Assert.That(bar.Value).IsEqualTo(tops.First(_ => _ > 0));
        await Assert.That(content.Top).IsEqualTo(inset - bar.Value);

        var before = bar.Value;
        Click(new(5, bar.Height - bar.Width - 2));
        await Assert.That(bar.Value).IsGreaterThan(before);
        await Assert.That(tops.Contains(bar.Value) || bar.Value == bar.MaxValue).IsTrue();
        await Assert.That(content.Top).IsEqualTo(inset - bar.Value);
    }

    static void Invoke(PaletteScrollBar bar, string name, params object[] arguments) =>
        typeof(PaletteScrollBar)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(bar, arguments);

    [Test]
    public async Task TheFocusedFieldIsScrolledTo()
    {
        using var form = new Form();
        form.ClientSize = new(900, 200);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new(-20000, -20000);
        var panel = new FormPanel
        {
            Dock = DockStyle.Fill
        };
        form.Controls.Add(panel);
        form.Show();
        panel.Apply(ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!);
        var content = panel.Controls.OfType<Panel>().Single();
        var last = Descendants(panel).Last(_ => _ is { CanSelect: true, Controls.Count: 0, TabStop: true });
        last.Select();
        var shown = panel.RectangleToClient(last.RectangleToScreen(last.ClientRectangle));
        await Assert.That(content.Top).IsLessThan(0);
        await Assert.That(panel.ClientRectangle.Contains(shown)).IsTrue();
    }

    static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (var grandchild in Descendants(child))
            {
                yield return grandchild;
            }
        }
    }
}

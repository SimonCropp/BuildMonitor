[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(Painting.Key)]
public class ThemedScrollBarTests
{
    [Test]
    public async Task ArrowsStepAndReport()
    {
        using var bar = Bar(value: 10);
        var moves = Moves(bar);
        bar.Press(new(5, bar.Height - 3));
        bar.Release();
        bar.Press(new(5, 3));
        bar.Release();
        await Assert.That(moves).IsEquivalentTo([11, 10], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task ArrowsStopAtTheEnds()
    {
        using var bar = Bar(value: 0);
        var moves = Moves(bar);
        bar.Press(new(5, 3));
        bar.Release();
        await Assert.That(moves).IsEmpty();

        bar.Apply(100, 20, 80);
        bar.Press(new(5, bar.Height - 3));
        bar.Release();
        await Assert.That(moves).IsEmpty();
    }

    [Test]
    public async Task AHeldArrowRepeatsOnlyWhileThePointerIsOnIt()
    {
        using var bar = Bar(value: 10);
        bar.Press(new(5, 3));
        bar.Repeat();
        await Assert.That(bar.Value).IsEqualTo(8);

        bar.MoveTo(new(500, 3));
        bar.Repeat();
        await Assert.That(bar.Value).IsEqualTo(8);
    }

    [Test]
    public async Task AHeldTrackPagesUntilTheThumbReachesThePointer()
    {
        using var bar = Bar(value: 0);
        var point = new Point(5, bar.Height / 2);
        bar.Press(point);
        await Assert.That(bar.Value).IsEqualTo(20);

        for (var i = 0; i < 20; i++)
        {
            bar.Repeat();
        }

        await Assert.That(bar.Hit(point)).IsEqualTo(ScrollPart.Thumb);
    }

    [Test]
    public async Task TheThumbDragsToBothEnds()
    {
        using var bar = Bar(value: 0);
        var grab = new Point(5, bar.Width + 5);
        await Assert.That(bar.Hit(grab)).IsEqualTo(ScrollPart.Thumb);

        bar.Press(grab);
        bar.MoveTo(new(5, 10_000));
        await Assert.That(bar.Value).IsEqualTo(80);

        bar.MoveTo(new(5, -10_000));
        await Assert.That(bar.Value).IsEqualTo(0);
    }

    // The small deltas of a touchpad, each less than a step.
    [Test]
    public async Task PartWheelNotchesAddUp()
    {
        using var bar = Bar(value: 10);
        for (var i = 0; i < 12; i++)
        {
            bar.Wheel(-10);
        }

        await Assert.That(bar.Value).IsEqualTo(13);
    }

    [Test]
    public async Task ApplyClampsAndDoesNotReport()
    {
        using var bar = Bar(value: 0);
        var moves = Moves(bar);
        bar.Apply(100, 20, 500);
        await Assert.That(bar.Value).IsEqualTo(80);
        await Assert.That(moves).IsEmpty();
    }

    // What the native bar did not do: the pointer is nowhere near, and the arrows are drawn.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ArrowsAreDrawnWithThePointerElsewhere(bool light)
    {
        var before = Palette.Light;
        Palette.Use(light ? Theme.Light : Theme.Dark);
        try
        {
            using var bar = Bar(value: 10);
            using var bitmap = new Bitmap(bar.Width, bar.Height);
            bar.DrawToBitmap(bitmap, bar.ClientRectangle);
            var middle = bar.Width / 2;
            await Assert.That(bitmap.GetPixel(middle, middle)).IsEqualTo(Palette.Dim);
            await Assert.That(bitmap.GetPixel(middle, bar.Height - 1 - middle)).IsEqualTo(Palette.Dim);
        }
        finally
        {
            Palette.Use(before ? Theme.Light : Theme.Dark);
        }
    }

    [Test]
    public async Task AFormTallerThanItsPanelScrolls()
    {
        using var panel = new FormPanel();
        panel.Size = new(900, 200);
        panel.Apply(ScreenBuilder.Build(Fixtures.Options(), Fixtures.Now).Form!);
        var bar = panel.Controls.OfType<ThemedScrollBar>().Single();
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
        panel.Controls.OfType<ThemedScrollBar>().Single().Wheel(-120);
        await Assert.That(content.Top).IsLessThan(top);
        await Assert.That(layouts).IsEqualTo(0);
    }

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

    static ThemedScrollBar Bar(int value)
    {
        var bar = new ThemedScrollBar
        {
            Height = 400
        };
        bar.Apply(100, 20, value);
        return bar;
    }

    static List<int> Moves(ThemedScrollBar bar)
    {
        List<int> moves = [];
        bar.Scrolled += moves.Add;
        return moves;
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

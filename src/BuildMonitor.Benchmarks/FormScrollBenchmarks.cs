/// <summary>
/// A notch of the wheel over the options page, which scrolls itself, against the same fields in a
/// panel that scrolls by AutoScroll, as it used to. Sizing every field again for each notch made
/// it nineteen times as slow. With Repaint set, the whole window is drawn after each.
/// </summary>
[MemoryDiagnoser]
public class FormScrollBenchmarks
{
    const int notch = 120;

    OffscreenForm autoForm = null!;
    OffscreenForm form = null!;
    FormPanel source = null!;
    Panel autoPanel = null!;
    PaletteScrollBar bar = null!;
    bool down;

    [Params(false, true)]
    public bool Repaint { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var size = new Size(1000, 300);
        var page = ScreenBuilder.Build(MonitorSession.OpenOptions(LargeAccount.State()), LargeAccount.Now).Form!;

        form = new(size);
        var panel = Fields(page);
        form.Controls.Add(panel);
        form.ShowPainting(panel);
        bar = panel.Controls.OfType<PaletteScrollBar>().Single();

        // The same fields, taken out of a panel of their own. It is kept to be disposed with them.
        source = Fields(page);
        autoPanel = new()
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new(12)
        };
        autoPanel.Controls.Add(source.Controls.OfType<Panel>().Single().Controls[0]);
        autoForm = new(size);
        autoForm.Controls.Add(autoPanel);
        autoForm.ShowPainting(autoPanel);

        // A page that fits has nowhere to go, and each notch would time nothing.
        if (bar.MaxValue < notch ||
            autoPanel.VerticalScroll.Maximum - autoPanel.VerticalScroll.LargeChange < notch)
        {
            throw new("The page is too short to scroll");
        }
    }

    static FormPanel Fields(FormPage page)
    {
        var panel = new FormPanel
        {
            Dock = DockStyle.Fill
        };
        panel.Apply(page);
        return panel;
    }

    [Benchmark(Baseline = true)]
    public void AutoScroll()
    {
        down = !down;
        autoPanel.AutoScrollPosition = new(0, down ? notch : 0);
        if (Repaint)
        {
            autoForm.Refresh();
        }
    }

    [Benchmark]
    public void Themed()
    {
        down = !down;
        bar.Wheel(down ? -notch : notch);
        if (Repaint)
        {
            form.Refresh();
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        form.Dispose();
        autoForm.Dispose();
        source.Dispose();
    }
}

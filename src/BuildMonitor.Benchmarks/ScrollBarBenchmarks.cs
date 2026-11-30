using BenchmarkDotNet.Configs;

/// <summary>
/// The scroll bar drawn by hand against the native one it replaced: moved by a row and painted, as
/// each step of a scroll does; painted whole, as a resize does; and handed the position it already
/// has, as most frames do. The first of each group is the native bar's.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class ScrollBarBenchmarks
{
    const int total = 1000;
    const int page = 20;

    OffscreenForm form = null!;
    VScrollBar native = null!;
    PaletteScrollBar themed = null!;
    int position;

    [GlobalSetup]
    public void Setup()
    {
        form = new(new(200, 900));
        native = new()
        {
            Height = 900,
            Maximum = total - 1,
            LargeChange = page
        };
        themed = new(Palette.ScrollBar)
        {
            Left = 100,
            Height = 900
        };
        themed.Apply(total, page, 0);
        form.Controls.Add(native);
        form.Controls.Add(themed);
        form.ShowPainting(native);
        form.ShowPainting(themed);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Move")]
    public void MoveNative()
    {
        native.Value = Next();
        native.Update();
    }

    [Benchmark]
    [BenchmarkCategory("Move")]
    public void MoveThemed()
    {
        themed.Apply(total, page, Next());
        themed.Update();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Paint")]
    public void PaintNative()
    {
        native.Invalidate();
        native.Update();
    }

    [Benchmark]
    [BenchmarkCategory("Paint")]
    public void PaintThemed()
    {
        themed.Invalidate();
        themed.Update();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Unchanged")]
    public void UnchangedNative()
    {
        native.Minimum = 0;
        native.Maximum = total - 1;
        native.LargeChange = page;
        native.SmallChange = 1;
        native.Value = position;
    }

    [Benchmark]
    [BenchmarkCategory("Unchanged")]
    public void UnchangedThemed() =>
        themed.Apply(total, page, position);

    int Next()
    {
        position = (position + 1) % (total - page);
        return position;
    }

    [GlobalCleanup]
    public void Cleanup() =>
        form.Dispose();
}

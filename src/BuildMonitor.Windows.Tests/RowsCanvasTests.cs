[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(Painting.Key)]
public class RowsCanvasTests
{
    /// <summary>
    /// Pinned rather than inherited: the theme is a process wide switch, and the form captures
    /// leave it wherever the last of them put it, so a canvas drew in whichever theme the test
    /// before it happened to end in.
    /// </summary>
    [Before(Test)]
    public void PinTheTheme() =>
        Palette.Use(Theme.Dark);

    [Test]
    public async Task ReportsClickedRowsAndDrains()
    {
        using var canvas = new RowsCanvas
        {
            Size = new(1000, 400)
        };
        var screen = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now);
        canvas.Apply(screen.Builds!, null);
        using var bitmap = new Bitmap(1000, 400);
        canvas.DrawToBitmap(bitmap, new(0, 0, 1000, 400));

        Click(canvas, MouseButtons.Left, 300, canvas.RowHeight * 2 + 5);
        var input = canvas.Drain();
        await Assert.That(input.ClickedRow).IsEqualTo(2);

        Click(canvas, MouseButtons.Right, 300, canvas.RowHeight + 5);
        input = canvas.Drain();
        await Assert.That(input.RightClickedRow).IsEqualTo(1);
        await Assert.That(input.ClickedRow).IsEqualTo(-1);

        await Assert.That(canvas.Drain().Any).IsFalse();
    }

    [Test]
    public async Task VisibleRowsFollowsTheHeight()
    {
        using var canvas = new RowsCanvas();
        canvas.Size = new(800, canvas.RowHeight * 7 + 3);
        await Assert.That(canvas.VisibleRows).IsEqualTo(7);
    }

    [Test]
    public async Task AWideRowReportsItsChips()
    {
        using var canvas = Drawn(1000);
        var row = FailedRow();
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == ChipKind.CopyLog);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    /// <summary>
    /// The folder chip is a picture rather than a label, so it is the one whose width does not come
    /// from measuring text. This says it still lands somewhere a click can reach.
    /// </summary>
    [Test]
    public async Task ARowReportsItsFolderChip()
    {
        var state = Fixtures.WithLocalRepos();
        using var canvas = Drawn(1000, state);
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main");
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == ChipKind.OpenDirectory);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    [Test]
    [Arguments(ChipKind.Build)]
    [Arguments(ChipKind.Branch)]
    public async Task ARowReportsTheLinksInItsText(ChipKind link)
    {
        using var canvas = Drawn(1000);
        var row = FailedRow();
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == link);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    [Test]
    public async Task ANameThatIsTheBuildsReportsTheRun()
    {
        // Octopus names the pipeline after the project, so the name is the only place the run is named.
        using var canvas = Drawn(1000);
        var row = Fixtures.RowOf(Fixtures.WithBuilds(), _ => _.Build?.PipelineName == "Deploy Web");
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == ChipKind.Build);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    [Test]
    public async Task ANarrowRowPutsItsLastChipsBehindAnOverflowChip()
    {
        // Narrow enough that the bar has already given way and the chips still do not all fit.
        using var canvas = Drawn(520);
        var row = FailedRow();
        var input = ClickAlong(canvas, row, _ => _.ClickedOverflowRow >= 0);
        await Assert.That(input.ClickedOverflowRow).IsEqualTo(row);
        await Assert.That(input.OverflowFrom).IsNotEqualTo(ChipKind.None);
    }

    [Test]
    public async Task AFontChangeMeasuresTheTextAgain()
    {
        // Widths are kept between paints, so a canvas that kept those of the font it was first drawn
        // in would size its columns for text smaller than it draws.
        using var larger = new Font("Segoe UI", 16f);
        using var changed = Drawn(1000);
        changed.Font = larger;
        using var fresh = new RowsCanvas
        {
            Font = larger,
            Size = new(1000, 400)
        };
        fresh.Apply(ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now).Builds!, null);

        await Assert.That(Png(changed).SequenceEqual(Png(fresh))).IsTrue();
    }

    /// <summary>
    /// A rebuild makes every list again, so a page is never the instance it was, and compared that
    /// way every row would be drawn again every second.
    /// </summary>
    [Test]
    public async Task APageRebuiltTheSameDrawsNothingAgain()
    {
        var state = Fixtures.WithBuilds();
        var drawn = ScreenBuilder.Build(state, Fixtures.Now).Builds!;
        var rebuilt = ScreenBuilder.Build(state with { Status = "Copied" }, Fixtures.Now).Builds!;
        await Assert.That(RowsCanvas.Changed(drawn, rebuilt)!).IsEmpty();
    }

    [Test]
    public async Task ASecondOnOnlyTheRowsThatSayItAreDrawnAgain()
    {
        var state = Fixtures.WithBuilds();
        var drawn = ScreenBuilder.Build(state, Fixtures.Now).Builds!;
        var next = ScreenBuilder.Build(state, Fixtures.Now + TimeSpan.FromSeconds(1)).Builds!;
        var changed = RowsCanvas.Changed(drawn, next)!;
        await Assert.That(changed).Contains(Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main"));
        await Assert.That(changed).DoesNotContain(FailedRow());
    }

    /// <summary>
    /// What moves every row: nothing drawn before, other texts to size the columns from, and a
    /// page still loading, whose spinner only turns when it is drawn.
    /// </summary>
    [Test]
    public async Task EveryRowIsDrawnAgainWhenTheColumnsMayMove()
    {
        var drawn = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now).Builds!;
        await Assert.That(RowsCanvas.Changed(null, drawn)).IsNull();
        await Assert.That(RowsCanvas.Changed(drawn, ScreenBuilder.Build(Fixtures.WithTwoFailures(), Fixtures.Now).Builds!)).IsNull();
        var loading = ScreenBuilder.Build(Fixtures.Connected(), Fixtures.Now).Builds!;
        await Assert.That(loading.Loading).IsTrue();
        await Assert.That(RowsCanvas.Changed(loading, loading)).IsNull();
    }

    /// <summary>
    /// The rows that changed drawn over the last paint come out as drawing every row does, and a
    /// click on a row left alone still finds what that paint recorded for it.
    /// </summary>
    [Test]
    public async Task RowsDrawnAloneComeOutAsDrawnWithTheRest()
    {
        var state = Fixtures.WithBuilds();
        var first = ScreenBuilder.Build(state, Fixtures.Now).Builds!;
        var second = ScreenBuilder.Build(state, Fixtures.Now + TimeSpan.FromSeconds(1)).Builds!;
        var changed = RowsCanvas.Changed(first, second)!;
        await Assert.That(changed.Count).IsBetween(1, second.Rows.Count - 1);

        using var canvas = new RowsCanvas
        {
            Size = new(1000, 400)
        };
        var everything = new Rectangle(0, 0, 1000, 400);
        using var inParts = new Bitmap(1000, 400);
        canvas.Apply(first, null);
        using (var graphics = Graphics.FromImage(inParts))
        {
            canvas.PaintRows(graphics, everything);
        }

        canvas.Apply(second, null);
        foreach (var row in changed)
        {
            using var graphics = Graphics.FromImage(inParts);
            var clip = new Rectangle(0, row * canvas.RowHeight, 1000, canvas.RowHeight);
            graphics.SetClip(clip);
            canvas.PaintRows(graphics, clip);
        }

        var input = ClickAlong(canvas, FailedRow(), _ => _.ClickedChip == ChipKind.CopyLog);
        await Assert.That(input.ClickedChipRow).IsEqualTo(FailedRow());

        using var whole = new Bitmap(1000, 400);
        using (var graphics = Graphics.FromImage(whole))
        {
            canvas.PaintRows(graphics, everything);
        }

        await Assert.That(Png(inParts).SequenceEqual(Png(whole))).IsTrue();
    }

    static byte[] Png(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

    static byte[] Png(RowsCanvas canvas)
    {
        using var bitmap = new Bitmap(canvas.Width, canvas.Height);
        canvas.DrawToBitmap(bitmap, new(0, 0, canvas.Width, canvas.Height));
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

    static RowsCanvas Drawn(int width) =>
        Drawn(width, Fixtures.WithBuilds());

    static RowsCanvas Drawn(int width, SessionState state)
    {
        var canvas = new RowsCanvas
        {
            Size = new(width, 400)
        };
        canvas.Apply(ScreenBuilder.Build(state, Fixtures.Now).Builds!, null);
        using var bitmap = new Bitmap(width, 400);
        canvas.DrawToBitmap(bitmap, new(0, 0, width, 400));
        return canvas;
    }

    /// <summary>
    /// The arrow is drawn in the name's cell and the name beside it is now a link, so the two have
    /// to be told apart: a click on the arrow that opened the repository would leave a closed group
    /// with no way to expand.
    /// </summary>
    [Test]
    public async Task AGroupsArrowSelectsTheRowRatherThanOpeningTheRepository()
    {
        var state = Fixtures.WithTwoFailures();
        using var canvas = Drawn(1000, state);
        var row = Fixtures.RowOf(state, _ => _.Kind == RowKind.Group);
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;

        // The first pixel of the name cell, which is where the arrow is drawn.
        Click(canvas, MouseButtons.Left, canvas.RowHeight + 11, y);
        var input = canvas.Drain();
        await Assert.That(input.ClickedRow).IsEqualTo(row);
        await Assert.That(input.ClickedChip).IsEqualTo(ChipKind.None);

        // And the name beside it still opens the repository.
        var opened = ClickAlong(canvas, row, _ => _.ClickedChip == ChipKind.Repo);
        await Assert.That(opened.ClickedChipRow).IsEqualTo(row);
    }

    /// <summary>
    /// The name column is as wide as its widest name, so the group with that name is the one row
    /// with no slack: sized as one text and drawn as two, arrow then name, it was cut short with an
    /// ellipsis beside an empty column. The link is as wide as what was drawn of the name, and the
    /// mark's share of it is read from a row with room to spare, because both depend on the fonts
    /// of the machine running the test.
    /// </summary>
    [Test]
    public async Task TheWidestGroupNameIsDrawnInFull()
    {
        const string name = "FluentDateTimeOffset";
        const string repo = $"VerifyTests/{name}";
        var state = MonitorSession.ApplyPoll(
            Fixtures.WithBuilds(),
            Fixtures.GitHub.Id,
            [
                ..Fixtures.GitHubPipelines,
                new($"{name}/test.yml", "test.yml", repo, repo, $"https://github.com/{repo}"),
                new($"{name}/docs.yml", "docs.yml", repo, repo, $"https://github.com/{repo}")
            ],
            [
                ..Fixtures.GitHubBuilds(),
                Passing(name, "test.yml", "7"),
                Passing(name, "docs.yml", "8")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        using var canvas = Drawn(1000, state);
        using var bold = new Font(canvas.Font, FontStyle.Bold);
        var group = Fixtures.RowOf(state, _ => _.Kind == RowKind.Group);
        var settled = Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/docs.yml/main");

        var mark = LinkWidth(canvas, settled, ChipKind.Repo) - TextRenderer.MeasureText("DiffEngine", canvas.Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
        var text = TextRenderer.MeasureText(name, bold, Size.Empty, TextFormatFlags.NoPrefix).Width;
        await Assert.That(LinkWidth(canvas, group, ChipKind.Repo)).IsEqualTo(mark + text);
    }

    /// <summary>
    /// Only a member is drawn indented, so a group on the page moves no build's second cell: every
    /// name sized as a member's, the column was an indent wider than anything drawn in it wherever
    /// a build's name was the widest.
    /// </summary>
    [Test]
    public async Task AGroupOnThePageDoesNotIndentTheBuilds()
    {
        const string key = "gh/Verify/test.yml/feature/inline";
        var alone = Fixtures.WithBuilds();
        var grouped = Fixtures.WithTwoFailures();
        using var aloneCanvas = Drawn(1000, alone);
        using var groupedCanvas = Drawn(1000, grouped);
        var expected = LinkSpan(aloneCanvas, Fixtures.RowOf(alone, _ => _.Build?.Key == key), ChipKind.Branch).Left;
        var actual = LinkSpan(groupedCanvas, Fixtures.RowOf(grouped, _ => _.Build?.Key == key), ChipKind.Branch).Left;
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// The room for the mark leading the second cell is reserved while any row of the page has
    /// one, in view or not. Read from the rows in view, a list scrolled to rows without one closed
    /// the room up, and every column after it moved as a row with a mark came back.
    /// </summary>
    [Test]
    public async Task ARowKeepsItsPlaceWhenTheRowsWithMarksAreOutOfView()
    {
        var page = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now).Builds!;
        await Assert.That(page.Rows[0].DetailIcon).IsEmpty();
        using var whole = Drawn(1000);
        using var scrolled = new RowsCanvas
        {
            Size = new(1000, 400)
        };
        scrolled.Apply(page with { Rows = [page.Rows[0]] }, null);
        using var bitmap = new Bitmap(1000, 400);
        scrolled.DrawToBitmap(bitmap, new(0, 0, 1000, 400));

        await Assert.That(LinkSpan(scrolled, 0, ChipKind.Pipeline)).IsEqualTo(LinkSpan(whole, 0, ChipKind.Pipeline));
    }

    static Build Passing(string name, string workflow, string run) =>
        Fixtures.Build(
            Fixtures.GitHub.Id,
            $"{name}/{workflow}",
            workflow,
            $"VerifyTests/{name}",
            "main",
            run,
            BuildStatus.Succeeded,
            started: Fixtures.Now - TimeSpan.FromHours(3),
            finished: Fixtures.Now - TimeSpan.FromHours(3) + TimeSpan.FromMinutes(2),
            branchUrl: $"https://github.com/VerifyTests/{name}/tree/main");

    /// <summary>
    /// While the chips are giving way the detail column is exactly as wide as it was sized, so the
    /// row with the widest detail has no slack, as the widest name has none in its column. Compared
    /// as pixels with the same row drawn with room to spare, because an ellipsis moves no link, and
    /// at a width found by narrowing the canvas, because where the chips start to give way depends
    /// on the fonts of the machine running the test.
    /// </summary>
    [Test]
    public async Task TheWidestDetailIsDrawnInFullWhileTheChipsGiveWay()
    {
        var state = Fixtures.WithBuilds();
        var row = FailedRow();
        var page = ScreenBuilder.Build(state, Fixtures.Now).Builds!;
        using var roomy = Drawn(1000, state);
        var widest = page.Details.MaxBy(_ => TextRenderer.MeasureText(_, roomy.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
        await Assert.That(string.Concat(page.Rows[row].Detail.Select(_ => _.Text))).IsEqualTo(widest);

        using var squeezed = Squeezed(state, row, page.Rows[row].Chips[0].Kind);
        var pipeline = LinkSpan(roomy, row, ChipKind.Pipeline);
        var branch = LinkSpan(roomy, row, ChipKind.Branch);
        await Assert.That(LinkSpan(squeezed, row, ChipKind.Branch)).IsEqualTo(branch);

        var strip = new Rectangle(pipeline.Left, roomy.RowHeight * row, branch.Right - pipeline.Left + 1, roomy.RowHeight);
        await Assert.That(Pixels(squeezed, strip).SequenceEqual(Pixels(roomy, strip))).IsTrue();
    }

    /// <summary>
    /// A run's link is as wide as the run was measured, and the next run starts where it ends.
    /// Measured without the flag it is drawn with, an ampersand was read as a mnemonic and left out
    /// of the width, so the link stopped short and the branch was drawn over the pipeline's end.
    /// </summary>
    [Test]
    public async Task ARunWithAnAmpersandIsMeasuredAsItIsDrawn()
    {
        const string pipeline = "Build & Test";
        var state = MonitorSession.ApplyPoll(
            Fixtures.WithBuilds(),
            Fixtures.GitHub.Id,
            [],
            [
                ..Fixtures.GitHubBuilds(),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "Reports/build.yml",
                    pipeline,
                    "VerifyTests/Reports",
                    "main",
                    "9",
                    BuildStatus.Failed,
                    started: Fixtures.Now - TimeSpan.FromMinutes(10),
                    finished: Fixtures.Now - TimeSpan.FromMinutes(8),
                    branchUrl: "https://github.com/VerifyTests/Reports/tree/main")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        using var canvas = Drawn(1000, state);
        var row = Fixtures.RowOf(state, _ => _.Build?.PipelineName == pipeline);
        var text = TextRenderer.MeasureText(pipeline, canvas.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        await Assert.That(LinkWidth(canvas, row, ChipKind.Pipeline)).IsEqualTo(text);
    }

    /// <summary>
    /// The canvas narrowed until the row keeps its first chip and puts the rest behind the overflow
    /// chip: the chips column has given up some of its width and still has some left, which is when
    /// the name and detail columns are exactly as wide as they were sized.
    /// </summary>
    static RowsCanvas Squeezed(SessionState state, int row, ChipKind first)
    {
        for (var width = 1000; width > 300; width -= 4)
        {
            var canvas = Drawn(width, state);
            var from = OverflowFrom(canvas, row);
            if (from != ChipKind.None &&
                from != first)
            {
                return canvas;
            }

            canvas.Dispose();
        }

        throw new("No width puts some of the row's chips behind the overflow chip");
    }

    /// <summary>
    /// The first of the chips the row's overflow chip stands in for, or none where it has no
    /// overflow chip.
    /// </summary>
    static ChipKind OverflowFrom(RowsCanvas canvas, int row)
    {
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;
        for (var x = canvas.Width - 1; x >= 0; x -= 2)
        {
            Click(canvas, MouseButtons.Left, x, y);
            var input = canvas.Drain();
            if (input.ClickedOverflowRow == row)
            {
                return input.OverflowFrom;
            }
        }

        return ChipKind.None;
    }

    static List<int> Pixels(RowsCanvas canvas, Rectangle area)
    {
        using var bitmap = new Bitmap(canvas.Width, canvas.Height);
        canvas.DrawToBitmap(bitmap, new(0, 0, canvas.Width, canvas.Height));
        var pixels = new List<int>();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                pixels.Add(bitmap.GetPixel(x, y).ToArgb());
            }
        }

        return pixels;
    }

    /// <summary>
    /// How far along a row a link runs, from the first pixel that reports it to the last.
    /// </summary>
    static int LinkWidth(RowsCanvas canvas, int row, ChipKind link)
    {
        var (left, right) = LinkSpan(canvas, row, link);
        return right - left + 1;
    }

    static (int Left, int Right) LinkSpan(RowsCanvas canvas, int row, ChipKind link)
    {
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;
        var reported = new List<int>();
        for (var x = 0; x < canvas.Width; x++)
        {
            Click(canvas, MouseButtons.Left, x, y);
            if (canvas.Drain().ClickedChip == link)
            {
                reported.Add(x);
            }
        }

        return (reported.Min(), reported.Max());
    }

    /// <summary>
    /// The mark before the name opens what the name does, which is the run on a row that broke
    /// and the repository on a settled one. A picture standing for the same page as the link
    /// beside it, and doing nothing, reads as a link that failed.
    /// </summary>
    [Test]
    [Arguments("gh/DiffEngine/docs.yml/main", ChipKind.Repo)]
    [Arguments("gh/Verify/test.yml/feature/inline", ChipKind.Build)]
    public async Task TheMarkBeforeTheNameOpensWhatTheNameDoes(string key, ChipKind expected)
    {
        var state = Fixtures.WithBuilds();
        using var canvas = Drawn(1000, state);
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == key);
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;

        // The first pixels of the name cell, which is where the mark is drawn.
        Click(canvas, MouseButtons.Left, canvas.RowHeight + 12, y);
        var input = canvas.Drain();
        await Assert.That(input.ClickedChip).IsEqualTo(expected);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    /// <summary>
    /// The mark before the branch is part of the branch's link, as the mark before the name is part
    /// of the name's. Measured as how far the link runs past its text, because where it lands
    /// depends on the fonts of the machine running the test.
    /// </summary>
    [Test]
    public async Task TheMarkBeforeTheBranchOpensTheBranch()
    {
        using var canvas = Drawn(1000);
        var row = FailedRow();
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;
        var reported = new List<int>();
        for (var x = 0; x < canvas.Width; x++)
        {
            Click(canvas, MouseButtons.Left, x, y);
            if (canvas.Drain().ClickedChip == ChipKind.Branch)
            {
                reported.Add(x);
            }
        }

        var text = TextRenderer.MeasureText("feature/inline", canvas.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        await Assert.That(reported.Max() - reported.Min() + 1).IsGreaterThanOrEqualTo(text + canvas.LogicalToDeviceUnits(16));
    }

    /// <summary>
    /// The folder chip is a bare picture, so its hover is the only thing that says which directory
    /// it opens. Without one it fell through to the row's own text, which is about the build.
    /// </summary>
    [Test]
    public async Task TheFolderChipSaysWhichDirectoryItOpens()
    {
        var state = Fixtures.WithLocalRepos();
        using var canvas = Drawn(1000, state);
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main");
        var directory = LocalRepos.Find(state.LocalRepos, RowProjection.Rows(state)[row].Build!)!;
        await Assert.That(TipAlong(canvas, row)).Contains($"Open folder: {directory}");
    }

    /// <summary>
    /// Hovers along a row from its right end and collects what each part says, because where a chip
    /// lands depends on the fonts of the machine running the test.
    /// </summary>
    static List<string> TipAlong(RowsCanvas canvas, int row)
    {
        var move = typeof(Control).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var tip = typeof(RowsCanvas).GetField("tipPending", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;
        var texts = new List<string>();
        for (var x = canvas.Width - 1; x >= 0; x -= 2)
        {
            move.Invoke(canvas, [new MouseEventArgs(MouseButtons.None, 0, x, y, 0)]);
            if (tip.GetValue(canvas) is string { Length: > 0 } text)
            {
                texts.Add(text);
            }
        }

        return texts;
    }

    /// <summary>
    /// A pull request's title opens it and its name opens its repository, and both reach the
    /// session as clicks in the pull requests' list rather than the builds'.
    /// </summary>
    [Test]
    [Arguments(ChipKind.PullRequest)]
    [Arguments(ChipKind.Repo)]
    public async Task APullRequestsRowReportsItsLinks(ChipKind link)
    {
        var state = PullRequestFixtures.OnPullRequests();
        using var canvas = DrawnPullRequests(1000, state);
        var row = PullRequestFixtures.RowOf(state, "1412");
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == link);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
        await Assert.That(input.Pane).IsEqualTo(Pane.PullRequests);
    }

    /// <summary>
    /// The pull requests' chips column is sized for their one chip rather than a build's five, so
    /// the checkout's folder still lands where a click can reach it.
    /// </summary>
    [Test]
    public async Task APullRequestsRowReportsItsFolderChip()
    {
        var state = PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos());
        using var canvas = DrawnPullRequests(1000, state);
        var row = PullRequestFixtures.RowOf(state, "640");
        var input = ClickAlong(canvas, row, _ => _.ClickedChip == ChipKind.OpenDirectory);
        await Assert.That(input.ClickedChipRow).IsEqualTo(row);
    }

    static RowsCanvas DrawnPullRequests(int width, SessionState state)
    {
        var canvas = new RowsCanvas
        {
            Size = new(width, 400),
            Pane = Pane.PullRequests
        };
        canvas.Apply(ScreenBuilder.Build(state, Fixtures.Now).PullRequests!, null);
        using var bitmap = new Bitmap(width, 400);
        canvas.DrawToBitmap(bitmap, new(0, 0, width, 400));
        return canvas;
    }

    static int FailedRow() =>
        Fixtures.RowOf(Fixtures.WithBuilds(), _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline");

    /// <summary>
    /// Clicks along a row from its right end until the canvas reports what is wanted, because where a
    /// chip lands depends on the fonts of the machine running the test.
    /// </summary>
    static MonitorInput ClickAlong(RowsCanvas canvas, int row, Func<MonitorInput, bool> wanted)
    {
        var y = canvas.RowHeight * row + canvas.RowHeight / 2;
        for (var x = canvas.Width - 1; x >= 0; x -= 2)
        {
            Click(canvas, MouseButtons.Left, x, y);
            var input = canvas.Drain();
            if (wanted(input))
            {
                return input;
            }
        }

        throw new("Nothing along the row reported what was wanted");
    }

    /// <summary>
    /// A precision touchpad sends deltas far under a notch. Each was divided on its own, so a slow
    /// scroll rounded every one of them to nothing and the rows never moved.
    /// </summary>
    [Test]
    public async Task SmallWheelDeltasAddUp()
    {
        using var canvas = new RowsCanvas();
        for (var step = 0; step < 12; step++)
        {
            Wheel(canvas, -10);
        }

        // A notch's worth, as three rows
        await Assert.That(canvas.Drain().ScrollDelta).IsEqualTo(3);

        Wheel(canvas, -30);
        await Assert.That(canvas.Drain().ScrollDelta).IsEqualTo(0);
        Wheel(canvas, -10);
        await Assert.That(canvas.Drain().ScrollDelta).IsEqualTo(1);

        // Back the other way, a notch at a time
        Wheel(canvas, 120);
        await Assert.That(canvas.Drain().ScrollDelta).IsEqualTo(-3);
    }

    static void Wheel(RowsCanvas canvas, int delta)
    {
        var method = typeof(Control).GetMethod("OnMouseWheel", BindingFlags.NonPublic | BindingFlags.Instance)!;
        method.Invoke(canvas, [new MouseEventArgs(MouseButtons.None, 0, 10, 10, delta)]);
    }

    static void Click(RowsCanvas canvas, MouseButtons button, int x, int y)
    {
        var method = typeof(Control).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)!;
        method.Invoke(canvas, [new MouseEventArgs(button, 1, x, y, 0)]);
    }
}

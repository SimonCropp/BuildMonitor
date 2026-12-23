/// <summary>
/// The <see cref="IMonitorWindow"/> backed by the native library. The only type in the app that
/// touches it, so everything else stays testable on a machine with no display.
/// <para>
/// On macOS the same library exports PlatformHeads' tray as well, which <see cref="NativeTray"/>
/// drives through PlatformHeads.Mac. Its events are AppKit's, dispatched by the pump in
/// <c>bm_present</c> like the window's, and its clicks are polled from the tray.
/// </para>
/// </summary>
sealed unsafe class NativeMonitorWindow :
    IMonitorWindow,
    ILoopHooks
{
    /// <summary>
    /// What <see cref="DisplayLost"/> runs. Static, since the library calls back through a plain
    /// function pointer, which carries no instance to find it on.
    /// </summary>
    static Action? sessionEnding;

    /// <summary>
    /// How long <see cref="PickDirectory"/> waits on the chooser between frames. One frame, so a
    /// window left up while the chooser is answered keeps up with the desktop.
    /// </summary>
    static readonly TimeSpan frame = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// Room for the path bm_pick_directory writes. Four times the longest macOS can make, and macOS
    /// is the only head with a panel of its own to write one, so nothing it can be answered with
    /// fails to fit.
    /// </summary>
    const int pathBytes = 4096;

    /// <summary>
    /// How wide the window is taken to be while the head reports 0, before it has drawn a frame to
    /// measure. A resize is applied only with both a width and a height, so passing the 0 on would
    /// drop the rows the head did measure. The width every head was taken to be before they
    /// reported one, and narrower than <see cref="Panes.SplitColumns"/>.
    /// </summary>
    const int defaultColumns = 120;

    ScreenPayload payload = new();
    PlacementSettler settler = new();
    long opened = Stopwatch.GetTimestamp();
    // The screen the payload was last built from.
    Screen? built;
    bool disposed;

    NativeMonitorWindow()
    {
    }

    public static IMonitorWindow? Open(string title, int width, int height, bool hidden, WindowPlacement? placement, out string? error)
    {
        error = null;
        int version;
        try
        {
            version = Bm.Version();
        }
        catch (DllNotFoundException exception)
        {
            error = $"Could not load the native renderer for this platform. {exception.Message}";
            return null;
        }
        catch (EntryPointNotFoundException exception)
        {
            error = $"The native renderer is missing an entry point. {exception.Message}";
            return null;
        }

        if (version != Bm.ExpectedVersion)
        {
            error = $"Native renderer version {version} does not match the expected {Bm.ExpectedVersion}.";
            return null;
        }

        if (!Init(title, width, height, placement, hidden, EmbeddedFont.Bytes(), EmbeddedFont.Emoji()))
        {
            error = "The native renderer could not open a window.";
            return null;
        }

        SetRowIcons();
        return new NativeMonitorWindow();
    }

    /// <summary>
    /// Handed over once, after bm_init has made the context a texture needs, so a frame names an
    /// icon rather than carrying its pixels every time it is presented.
    /// </summary>
    static void SetRowIcons()
    {
        // Every picture a row can name, under the name it names it by: the two marks it leads its
        // cells with, a pull request's review mark leading its second, the branch's mark, and its
        // chips, which are drawn as pictures rather than labels. The names are what
        // BuildRow.NameIcon, DetailIcon, DetailSpan.Icon and RowChip.Icon carry, and what bm.cpp
        // and BuildsRenderer.swift look each image up by. A name left out here is drawn as nothing.
        foreach (var name in ProviderMarks.All
                     .Concat(RepoHosts.All)
                     .Concat(ReviewMarks.All)
                     .Append(DetailSpan.BranchIcon)
                     .Concat(RowChips.Icons))
        {
            SetRowIcon(name);
        }
    }

    static void SetRowIcon(string name)
    {
        var bytes = Images.Glyph(name, 32);
        if (bytes is null)
        {
            return;
        }

        fixed (byte* pointer = bytes)
        {
            Bm.SetRowIcon(name, pointer, bytes.Length);
        }
    }

    static bool Init(string title, int width, int height, WindowPlacement? placement, bool hidden, byte[] font, byte[] emoji)
    {
        var placed = Placement(placement);
        fixed (byte* bytes = font)
        fixed (byte* emojiBytes = emoji)
        {
            return Bm.Init(width, height, title, bytes, font.Length, emojiBytes, emoji.Length, 17f, &placed, hidden ? 1 : 0) == 1;
        }
    }

    /// <summary>
    /// Known is 0 for none, which bm_init takes as a first start.
    /// </summary>
    public static BmPlacement Placement(WindowPlacement? placement)
    {
        if (placement is not { } known)
        {
            return default;
        }

        return new()
        {
            X = known.X,
            Y = known.Y,
            Width = known.Width,
            Height = known.Height,
            Maximized = known.Maximized ? 1 : 0,
            Known = 1
        };
    }

    public static WindowPlacement? Placement(BmPlacement placement)
    {
        if (placement.Known == 0)
        {
            return null;
        }

        return new(placement.X, placement.Y, placement.Width, placement.Height, placement.Maximized != 0);
    }

    public bool Present(Screen screen)
    {
        // The loop hands back the same instance until the state changes or the clock ticks over,
        // and flattening it again every frame made about 1.4 MB of garbage a second.
        if (!ReferenceEquals(screen, built))
        {
            payload.Build(screen);
            built = screen;
        }

        return payload.Present() == 1;
    }

    /// <summary>
    /// bm_present already waits out a frame for input, inside the renderer where the managed side
    /// cannot add a handle to what it waits on.
    /// </summary>
    public bool Wait(TimeSpan timeout, WaitHandle wake) =>
        false;

    public bool Capture(Screen screen, int width, int height, string pngPath)
    {
        payload.Build(screen);
        built = screen;
        return payload.Capture(width, height, pngPath) == 1;
    }

    public MonitorInput Poll()
    {
        BmInput input;
        Bm.PollInput(&input);
        var value = input.ChangedValue is null || input.ChangedValueLength <= 0
            ? ""
            : Encoding.UTF8.GetString(input.ChangedValue, input.ChangedValueLength);
        IReadOnlyList<FieldChange>? changes = null;
        if (input.ChangedField >= 0 &&
            input.ChangedField < payload.FieldIds.Count)
        {
            changes = [new(payload.FieldIds[input.ChangedField], value)];
        }

        return new(
            Key: Key((BmKey) input.Key),
            ClickedButton: input.ClickedButton,
            ClickedRow: input.ClickedRow,
            ClickedChipRow: input.ClickedChipRow,
            ClickedChip: (ChipKind) input.ClickedChip,
            ClickedOverflowRow: input.ClickedOverflowRow,
            OverflowFrom: (ChipKind) input.OverflowFrom,
            HoveredChipRow: input.HoveredChipRow,
            HoveredChip: (ChipKind) input.HoveredChip,
            RightClickedRow: input.RightClickedRow,
            ClickToggles: (input.ClickModifiers & BmFlags.ClickToggles) != 0,
            ClickExtends: (input.ClickModifiers & BmFlags.ClickExtends) != 0,
            ClickedMenuItem: input.ClickedMenuItem,
            MenuClosed: input.MenuClosed != 0,
            FieldChanges: changes,
            ClickedField: input.ClickedField >= 0 &&
                          input.ClickedField < payload.FieldIds.Count ? payload.FieldIds[input.ClickedField] : null,
            Search: input.ChangedField == Bm.SearchField ? value : null,
            ScrollDelta: input.ScrollDelta,
            ScrollTo: input.ScrollTo,
            CloseRequested: input.CloseRequested != 0,
            Columns: input.Columns > 0 ? input.Columns : defaultColumns,
            Rows: Math.Max(1, input.Rows) + ScreenBuilder.Chrome,
            Placement: settler.Poll(Placement(input.Placement), Stopwatch.GetElapsedTime(opened)),
            Minimized: input.Minimized != 0,
            Pane: List(input.List));
    }

    /// <summary>
    /// Null for -1, the active list, as for anything the library has no list for.
    /// </summary>
    static Pane? List(int list) =>
        list switch
        {
            (int) Pane.Builds => Pane.Builds,
            (int) Pane.PullRequests => Pane.PullRequests,
            _ => null
        };

    /// <summary>
    /// Explicit rather than a cast: the library reports only the keys a window can produce and
    /// the two enums deliberately do not line up.
    /// </summary>
    static CommandKind Key(BmKey key) =>
        key switch
        {
            BmKey.ScrollUp => CommandKind.ScrollUp,
            BmKey.ScrollDown => CommandKind.ScrollDown,
            BmKey.PageUp => CommandKind.PageUp,
            BmKey.PageDown => CommandKind.PageDown,
            BmKey.Home => CommandKind.ScrollHome,
            BmKey.End => CommandKind.ScrollEnd,
            BmKey.NextRow => CommandKind.NextRow,
            BmKey.PreviousRow => CommandKind.PreviousRow,
            BmKey.OpenBuild => CommandKind.OpenBuild,
            BmKey.Retry => CommandKind.Retry,
            BmKey.CancelBuild => CommandKind.Cancel,
            BmKey.Refresh => CommandKind.Refresh,
            BmKey.Copy => CommandKind.CopyBuildUrl,
            BmKey.Back => CommandKind.CancelForm,
            BmKey.Hide => CommandKind.Hide,
            BmKey.Quit => CommandKind.Quit,
            BmKey.CopyStatus => CommandKind.CopyStatus,
            BmKey.CopyLog => CommandKind.CopyLog,
            BmKey.Triage => CommandKind.Triage,
            BmKey.OpenMenu => CommandKind.OpenMenu,
            BmKey.NextList => CommandKind.NextPane,
            BmKey.ShowBuilds => CommandKind.ShowBuildsPane,
            BmKey.ShowPullRequests => CommandKind.ShowPullRequestsPane,
            BmKey.SelectAll => CommandKind.SelectAll,
            BmKey.ExtendUp => CommandKind.ExtendUp,
            BmKey.ExtendDown => CommandKind.ExtendDown,
            _ => CommandKind.None
        };

    public void SetHidden(bool hidden)
    {
        if (hidden)
        {
            settler.Hidden();
        }

        Bm.SetHidden(hidden ? 1 : 0);
    }

    public void Focus() =>
        Bm.Focus();

    /// <summary>
    /// Nothing to run: neither library has a modal loop of its own that would hold the loop's
    /// thread, as user32 does.
    /// </summary>
    public Func<Screen>? Frame
    {
        set
        {
        }
    }

    /// <summary>
    /// Heard as the X server goes, which on Linux is how a logoff ends the process, from inside
    /// whichever call was reading its events. On macOS it is heard at a logout, restart or
    /// shutdown, from inside the present that pumped AppKit's quit, and AppKit ends the process
    /// once it returns: PlatformHeadsMac's <c>TerminateGuard</c>, which would otherwise cancel the
    /// logout by refusing the quit.
    /// </summary>
    public Action? SessionEnding
    {
        set
        {
            sessionEnding = value;
            Bm.OnDisplayLost(value is null ? null : &DisplayLost);
        }
    }

    /// <summary>
    /// Nothing may be thrown back into the library, which would end the process before Xlib had
    /// said why.
    /// </summary>
    [UnmanagedCallersOnly]
    static void DisplayLost()
    {
        try
        {
            sessionEnding?.Invoke();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Failed while the session was ending");
        }
    }

    /// <summary>
    /// Always true: bm_set_clipboard returns void, and both backends own their pasteboard rather
    /// than asking a desktop that can refuse, the way Windows does. Answering with a guess at a
    /// failure would cost the text three attempts and an untrue status.
    /// </summary>
    public bool SetClipboard(string text)
    {
        Bm.SetClipboard(text);
        return true;
    }

    /// <summary>
    /// The library's own panel where it has one, which on macOS is what this has to be: a chooser
    /// run as a program of its own puts its window up from another process, so nothing pumps this
    /// head's events while it is up and the window beachballs in front of it within a second.
    /// bm_pick_directory is modal and pumps as it waits, which is what the WinForms head gets from
    /// ShowDialog. The loop calls this between frames and outside the host's mutation, so polls and
    /// the socket go on changing the state while it is up.
    /// <para>
    /// -1 is a head with no panel, which is Linux. The desktop's chooser is another process there
    /// too, so it is waited for off the loop with frames still going out and input drained and
    /// dropped, which is what a modal means here. The chooser is PlatformHeads'
    /// <see cref="DesktopDialog"/>: zenity's, or kdialog's on KDE. With neither installed it is
    /// null, and the path field beside the Browse button is the fallback, so a missing chooser
    /// costs the user a paste rather than the option.
    /// </para>
    /// </summary>
    public string? PickDirectory(string? start)
    {
        var buffer = new byte[pathBytes];
        int written;
        fixed (byte* pointer = buffer)
        {
            written = Bm.PickDirectory(start, pointer, buffer.Length);
        }

        if (written >= 0)
        {
            if (written == 0)
            {
                return null;
            }

            return Encoding.UTF8.GetString(buffer, 0, written);
        }

        if (DesktopDialog.ForPlatform() is not { } dialog)
        {
            Log.Information("Neither zenity nor kdialog is installed, so the code directory has to be typed");
            return null;
        }

        var picking = Task.Run(() => dialog.PickFolder("Choose your code directory", start));
        while (!picking.Wait(frame))
        {
            payload.Present();
            BmInput dropped;
            Bm.PollInput(&dropped);
        }

        return picking.Result;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Bm.Shutdown();
    }
}

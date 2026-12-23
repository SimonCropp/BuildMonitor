/// <summary>
/// The WinForms <see cref="IMonitorWindow"/>. Pumped, not inverted: <see cref="MonitorProgram"/>
/// owns the loop, so a frame is one <see cref="Application.DoEvents"/> rather than
/// <see cref="Application.Run()"/>. That is what keeps the loop shared with the native heads.
/// DoEvents is safe here because the state is behind <see cref="SessionHost"/>. The one thing that
/// nests a loop is <see cref="PickDirectory"/>, and it is called by the loop between frames rather
/// than from a paint, and outside the host's mutation: the frame loop is simply stopped while the
/// chooser is up, which is what a modal means, while polls and the socket go on changing the state.
/// The waiting, the hiding and the raising are <see cref="HeadForm"/>'s.
/// </summary>
sealed class FormsMonitorWindow :
    IMonitorWindow,
    ILoopHooks
{
    MonitorForm form;
    SessionEndWindow? sessionEnd;
    bool disposed;

    FormsMonitorWindow(MonitorForm form) =>
        this.form = form;

    public static IMonitorWindow? Open(string title, int width, int height, bool hidden, WindowPlacement? placement, out string? error)
    {
        error = null;
        try
        {
            var form = new MonitorForm(title, width, height, placement);
            if (!hidden)
            {
                form.Show();
            }

            return new FormsMonitorWindow(form);
        }
        catch (Exception exception)
        {
            error = $"Could not create the window: {exception.Message}";
            return null;
        }
    }

    public bool Present(Screen screen)
    {
        if (form.IsDisposed)
        {
            return false;
        }

        // The loop is here, so no modal loop is holding the thread: see HeadForm.LoopReturned.
        form.LoopReturned();
        form.Apply(screen);
        Application.DoEvents();
        return !form.IsDisposed;
    }

    public Func<Screen>? Frame
    {
        set => form.Frame = value;
    }

    /// <summary>
    /// Heard by a window of its own rather than through <see cref="HeadForm.SessionEnding"/>,
    /// which is raised only as the form is closed: a tray started hidden may never have made the
    /// form's window, and a window that does not exist is told nothing.
    /// </summary>
    public Action? SessionEnding
    {
        set
        {
            sessionEnd?.Dispose();
            sessionEnd = value is null
                ? null
                : new SessionEndWindow(value, _ => Log.Error(_, "Failed while the session was ending"));
        }
    }

    public bool Wait(TimeSpan timeout, WaitHandle wake)
    {
        form.WaitForFrame(timeout, wake);
        return true;
    }

    public MonitorInput Poll() =>
        form.Drain();

    public void SetHidden(bool hidden)
    {
        if (hidden)
        {
            form.Hide();
            return;
        }

        form.ShowRestored();
    }

    public void Focus() =>
        form.Raise();

    public WindowPlacement? Placement =>
        form.Placement;

    public bool SetClipboard(string text)
    {
        if (FormsClipboard.Set(text, out var failure))
        {
            return true;
        }

        Log.Warning(failure, "Could not put {Length} characters on the clipboard", text.Length);
        return false;
    }

    public string? PickDirectory(string? start)
    {
        try
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Choose your code directory",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false
            };
            if (Directory.Exists(start))
            {
                dialog.SelectedPath = start;
            }

            if (dialog.ShowDialog(form) == DialogResult.OK)
            {
                return dialog.SelectedPath;
            }

            return null;
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Could not ask for a directory");
            return null;
        }
    }

    public bool Capture(Screen screen, int width, int height, string pngPath)
    {
        form.Apply(screen);
        form.ClientSize = new(width, height);
        using var bitmap = new Bitmap(width, height);
        form.DrawToBitmap(bitmap, new(0, 0, width, height));
        bitmap.Save(pngPath, ImageFormat.Png);
        return true;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        sessionEnd?.Dispose();
        if (!form.IsDisposed)
        {
            form.CloseForReal();
        }

        form.Dispose();
    }
}

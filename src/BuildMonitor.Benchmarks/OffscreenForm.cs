/// <summary>
/// A window to paint in that stays out of the way of whoever runs the benchmarks. Off the screen
/// rather than hidden, since nothing in a hidden window is ever asked to paint, and shown without
/// taking the focus.
/// </summary>
sealed class OffscreenForm : Form
{
    public OffscreenForm(Size size)
    {
        ClientSize = size;
        StartPosition = FormStartPosition.Manual;
        Location = new(-20000, -20000);
        ShowInTaskbar = false;
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>
    /// Shows it, and fails where the control does not paint when asked: a benchmark of painting
    /// would otherwise time nothing, and look fast.
    /// </summary>
    public void ShowPainting(Control control)
    {
        Show();
        Application.DoEvents();
        var painted = new PaintListener(control);
        control.Invalidate();
        control.Update();
        painted.ReleaseHandle();
        if (!painted.Painted)
        {
            throw new($"{control.GetType().Name} was not asked to paint");
        }
    }
}

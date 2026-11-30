/// <summary>
/// Hears whether a control is sent WM_PAINT. A native control raises no Paint event.
/// </summary>
sealed class PaintListener : NativeWindow
{
    const int paint = 0x000F;

    public PaintListener(Control control) =>
        AssignHandle(control.Handle);

    public bool Painted { get; private set; }

    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        if (m.Msg == paint)
        {
            Painted = true;
        }

        base.WndProc(ref m);
    }
}

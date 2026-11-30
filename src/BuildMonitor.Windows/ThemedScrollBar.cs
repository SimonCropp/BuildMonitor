/// <summary>
/// A vertical scroll bar drawn by hand, whose arrows are always there. The theme Windows 11 gives
/// the native one has no arrow to draw until the pointer is over the bar, under any of its
/// subclasses, and painting one over it does not last: the fade as the pointer leaves is drawn
/// with no message to the control, so nothing hears that the arrow has gone.
/// <para>
/// A press is tracked with the mouse captured and a timer, so unlike the native bar it holds the
/// thread in no modal loop, and it takes its colours from the palette, so it follows a theme change
/// without a restart.
/// </para>
/// </summary>
sealed class ThemedScrollBar : Control
{
    const int repeatDelay = 300;
    const int repeatInterval = 50;

    readonly System.Windows.Forms.Timer repeat = new();
    int total;
    int page = 1;
    ScrollPart hot;
    ScrollPart pressed;
    Point pointer;
    int grabbedAt;
    int wheel;

    /// <summary>
    /// Raised when the user moves the bar, and not by <see cref="Apply"/>.
    /// </summary>
    public event Action<int>? Scrolled;

    public ThemedScrollBar()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        // A click is for the bar alone: the rows or the field being typed in keep the focus. Nor is
        // the second of two quick ones a double click, which would not be another step.
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.ScrollBar;
        AccessibleName = "Vertical";
        Width = BarWidth;
        repeat.Tick += (_, _) => Repeat();
    }

    public int Value { get; private set; }

    /// <summary>
    /// How far an arrow moves. A notch of the wheel is three.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SmallChange { get; set; } = 1;

    public int MaxValue => Math.Max(0, total - page);

    public void Apply(int total, int page, int value)
    {
        page = Math.Max(1, page);
        value = Math.Clamp(value, 0, Math.Max(0, total - page));
        if (this.total == total &&
            this.page == page &&
            Value == value)
        {
            return;
        }

        this.total = total;
        this.page = page;
        Value = value;
        Invalidate();
    }

    int BarWidth => SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);

    // Whatever docks or rescales it, the width is the one Windows has for the display it is on.
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) =>
        base.SetBoundsCore(x, y, BarWidth, height, specified | BoundsSpecified.Width);

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Width = BarWidth;
        Invalidate();
    }

    int ArrowHeight => Math.Min(Width, Height / 2);

    int TrackHeight => Height - 2 * ArrowHeight;

    int ThumbHeight
    {
        get
        {
            var share = (int) ((long) TrackHeight * page / Math.Max(total, page));
            return Math.Min(TrackHeight, Math.Max(share, LogicalToDeviceUnits(20)));
        }
    }

    int Travel => TrackHeight - ThumbHeight;

    Rectangle Thumb
    {
        get
        {
            int top;
            if (pressed == ScrollPart.Thumb)
            {
                // Under the pointer rather than at the value, which moves a whole row at a time
                top = Math.Clamp(pointer.Y - grabbedAt, ArrowHeight, ArrowHeight + Travel);
            }
            else
            {
                top = ArrowHeight + (int) ((long) Travel * Value / Math.Max(1, MaxValue));
            }

            return new(0, top, Width, ThumbHeight);
        }
    }

    public ScrollPart Hit(Point point)
    {
        if (!ClientRectangle.Contains(point))
        {
            return ScrollPart.None;
        }

        if (point.Y < ArrowHeight)
        {
            return ScrollPart.UpArrow;
        }

        if (point.Y >= Height - ArrowHeight)
        {
            return ScrollPart.DownArrow;
        }

        var thumb = Thumb;
        if (point.Y < thumb.Top)
        {
            return ScrollPart.AboveThumb;
        }

        if (point.Y >= thumb.Bottom)
        {
            return ScrollPart.BelowThumb;
        }

        return ScrollPart.Thumb;
    }

    public void Press(Point point)
    {
        pointer = point;
        var part = Hit(point);
        grabbedAt = point.Y - Thumb.Top;
        pressed = part;
        hot = part;
        Invalidate();
        if (part is ScrollPart.None or ScrollPart.Thumb)
        {
            return;
        }

        Step(part);
        repeat.Interval = repeatDelay;
        repeat.Start();
    }

    public void MoveTo(Point point)
    {
        pointer = point;
        if (pressed == ScrollPart.Thumb)
        {
            if (Travel > 0)
            {
                var offset = Math.Clamp(point.Y - grabbedAt - ArrowHeight, 0, Travel);
                // Rounded, so the last row is reached at the end of the track and not past it
                Move((int) (((long) offset * MaxValue + Travel / 2) / Travel));
            }

            Invalidate();
            return;
        }

        var part = Hit(point);
        if (hot != part)
        {
            hot = part;
            Invalidate();
        }
    }

    public void Release()
    {
        repeat.Stop();
        if (pressed == ScrollPart.None)
        {
            return;
        }

        pressed = ScrollPart.None;
        hot = Hit(pointer);
        Invalidate();
    }

    /// <summary>
    /// What an arrow or the track does again while it is held, as long as the pointer is still on
    /// it. The track stops being under the pointer once the thumb has reached it.
    /// </summary>
    public void Repeat()
    {
        repeat.Interval = repeatInterval;
        if (Hit(pointer) == pressed)
        {
            Step(pressed);
        }
    }

    /// <summary>
    /// A turn of the wheel, over the bar or over what it scrolls. What is short of one step is kept
    /// for the next, or the small deltas of a touchpad would each round to nothing.
    /// </summary>
    public void Wheel(int delta)
    {
        wheel -= delta * SmallChange * 3;
        var steps = wheel / SystemInformation.MouseWheelScrollDelta;
        wheel -= steps * SystemInformation.MouseWheelScrollDelta;
        Move(Value + steps);
    }

    void Step(ScrollPart part)
    {
        switch (part)
        {
            case ScrollPart.UpArrow:
                Move(Value - SmallChange);
                break;
            case ScrollPart.DownArrow:
                Move(Value + SmallChange);
                break;
            case ScrollPart.AboveThumb:
                Move(Value - page);
                break;
            case ScrollPart.BelowThumb:
                Move(Value + page);
                break;
        }
    }

    new void Move(int value)
    {
        value = Math.Clamp(value, 0, MaxValue);
        if (Value == value)
        {
            return;
        }

        Value = value;
        Invalidate();
        Scrolled?.Invoke(value);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Press(e.Location);
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        MoveTo(e.Location);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Release();
        }

        base.OnMouseUp(e);
    }

    // The press ends with the capture too, however it went: a dialog that opened over the window
    // would otherwise leave an arrow repeating with no release to come.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
        {
            Release();
        }

        base.OnMouseCaptureChanged(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            Release();
            wheel = 0;
        }

        base.OnVisibleChanged(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hot = ScrollPart.None;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Wheel(e.Delta);
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }

        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.Clear(Palette.Surface);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var inset = LogicalToDeviceUnits(5);
        var thumb = Rectangle.Inflate(Thumb, -inset, 0);
        if (thumb is { Width: > 0, Height: > 0 })
        {
            using var brush = new SolidBrush(Color(ScrollPart.Thumb));
            graphics.FillRoundedRectangle(brush, thumb, new(thumb.Width, thumb.Width));
        }

        DrawArrow(graphics, ScrollPart.UpArrow, ArrowHeight / 2f, -1);
        DrawArrow(graphics, ScrollPart.DownArrow, Height - ArrowHeight / 2f, 1);
    }

    void DrawArrow(Graphics graphics, ScrollPart part, float middle, int direction)
    {
        var across = Width / 2f;
        var half = Width * 0.24f;
        var rise = Width * 0.14f * direction;
        using var brush = new SolidBrush(Color(part));
        graphics.FillPolygon(
            brush,
            [
                new PointF(across - half, middle - rise),
                new PointF(across + half, middle - rise),
                new PointF(across, middle + rise)
            ]);
    }

    Color Color(ScrollPart part)
    {
        if (pressed == part ||
            (pressed == ScrollPart.None && hot == part))
        {
            return Palette.Text;
        }

        return Palette.Dim;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            repeat.Dispose();
        }

        base.Dispose(disposing);
    }
}

// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmRow
{
    public int Status;
    public int Flags;
    public BmString Name;
    public BmString Detail;
    public BmString NameIcon;
    public BmString DetailIcon;
    public BmString Timing;
    public int ChipOffset;
    public int ChipCount;
    public float Progress;
    public int NameLink;
    public int DetailIconLink;
    public int StatusLink;
    public int SpanOffset;
    public int SpanCount;
    public BmString Author;
    public int TooltipOffset;
    public int TooltipCount;
}

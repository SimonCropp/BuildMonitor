// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmSpan
{
    public BmString Text;
    public BmString Icon;
    public int Link;
}

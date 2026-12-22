// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmTab
{
    public BmString Label;
    public BmString Count;
    public BmString Tooltip;
    public int Attention;
}

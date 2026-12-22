// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmChip
{
    public BmString Label;
    public BmString Tooltip;
    public BmString Icon;
    public BmString Text;
    public int Kind;
}

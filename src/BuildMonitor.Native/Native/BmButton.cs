// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmButton
{
    public BmString Label;
    public BmString Tooltip;
    public int Flags;
}

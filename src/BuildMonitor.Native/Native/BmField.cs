// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmField
{
    public int Kind;
    public int Flags;
    public BmString Id;
    public BmString Label;
    public BmString Value;
    public BmString Hint;
    public BmString Note;
    public int OptionOffset;
    public int OptionCount;
}

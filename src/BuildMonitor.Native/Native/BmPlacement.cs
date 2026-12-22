// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmPlacement
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int Maximized;
    public int Known;
}

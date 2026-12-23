// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmInput
{
    public int Key;
    public int ClickedButton;
    public int ClickedRow;
    public int ClickedChipRow;
    public int ClickedChip;
    public int ClickedOverflowRow;
    public int OverflowFrom;
    public int HoveredChipRow;
    public int HoveredChip;
    public int RightClickedRow;
    public int ClickedMenuItem;
    public int MenuClosed;
    public int ChangedField;
    public byte* ChangedValue;
    public int ChangedValueLength;
    public int ClickedField;
    public int ScrollDelta;
    public int ScrollTo;
    public int CloseRequested;
    public int Rows;
    public BmPlacement Placement;
    public int Minimized;
    public int List;
    public int Columns;
    public int ClickModifiers;
}

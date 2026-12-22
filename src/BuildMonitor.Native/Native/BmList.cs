// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmList
{
    public BmString Header;
    public BmRow* Rows;
    public int RowCount;
    public int ScrollTop;
    public int TotalRows;
    public int SelectedRow;
    public int Loading;
    public int NameMarks;
    public int DetailMarks;
    public BmString* Names;
    public int NameCount;
    public int GroupNameCount;
    public int MemberNameCount;
    public int MarkedGroupNameCount;
    public BmString* Details;
    public int DetailCount;
    public int MarkedDetailCount;
    public BmString* Authors;
    public int AuthorCount;
    public BmString SearchTooltip;
    public BmString Empty;
}

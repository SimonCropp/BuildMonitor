// ReSharper disable InconsistentNaming
// Mirrors native/include/bm.h. BmStructTests pins the sizes.

[StructLayout(LayoutKind.Sequential)]
struct BmScreen
{
    public byte* Strings;
    public int StringsLength;

    public int Page;
    public BmString Title;
    public BmString Status;
    public BmString StatusTooltip;

    public int Layout;
    public int ActiveList;
    // bm.h's lists[2] and tabs[2], as fields rather than inline arrays, which the marshaller's
    // SizeOf and OffsetOf that BmStructTests pins the layout with do not lay out. An array of two
    // in C is laid out as two fields one after the other.
    public BmList Builds;
    public BmList PullRequests;
    public BmTab BuildsTab;
    public BmTab PullRequestsTab;
    public BmChip* Chips;
    public int ChipCount;
    public BmSpan* Spans;
    public int SpanCount;
    public BmTooltip* Tooltips;
    public int TooltipCount;
    public BmString Search;

    public BmString FormTitle;
    public BmField* Fields;
    public int FieldCount;
    public BmString* Options;
    public int OptionCount;

    public BmButton* Buttons;
    public int ButtonCount;

    public BmMenuItem* Menu;
    public int MenuCount;
    public int MenuRow;
    public int MenuOverflow;
    public int MenuList;

    public int Theme;

    public int Generation;
}

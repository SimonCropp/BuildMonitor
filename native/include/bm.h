/*
 * BuildMonitor native head.
 *
 * This is a renderer for a screen model, not a toolkit binding. All application logic, state and
 * layout live in C#; the managed side marshals one flat, blittable description of the frame and
 * this library turns it into pixels. Every string is a byte offset and length into
 * BmScreen.strings, a single UTF-8 blob, so a frame is one allocation on the managed side and no
 * per-string marshalling.
 *
 * Two implementations share this header: native/src/bm.cpp (raylib and Dear ImGui, Linux) and
 * native/swift (AppKit, macOS). The managed side does not know which one it loaded.
 */
#ifndef BM_H
#define BM_H

#include <stdint.h>

#if defined(_WIN32)
#define BM_API __declspec(dllexport)
#else
#define BM_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* A run of UTF-8 in BmScreen.strings. length 0 means absent. */
typedef struct BmString {
    int32_t offset;
    int32_t length;
} BmString;

enum BmPage {
    BM_PAGE_BUILDS = 0,
    BM_PAGE_FORM = 1
};

/* Keep in sync with BuildStatus.cs */
enum BmStatus {
    BM_STATUS_QUEUED = 0,
    BM_STATUS_RUNNING = 1,
    BM_STATUS_SUCCEEDED = 2,
    BM_STATUS_FAILED = 3,
    BM_STATUS_CANCELLED = 4,
    BM_STATUS_UNKNOWN = 5
};

enum BmRowFlags {
    /* Drawn highlighted. Several rows carry it while several are picked out together. */
    BM_ROW_SELECTED = 1 << 0,
    /* A project's group: name is the project and detail its count. No chips. */
    BM_ROW_GROUP = 1 << 1,
    /* A group whose members follow it. */
    BM_ROW_EXPANDED = 1 << 2,
    /* A build under its open group. name is empty. */
    BM_ROW_MEMBER = 1 << 3
};

/*
 * Keep in sync with ChipKind.cs. The chips that are drawn come in the order of these values, links
 * then actions, and a click reports the kind rather than a position. The kinds that are never drawn
 * as a chip sit outside that order and are added at the end, so the numbers a built binary already
 * reports keep their meaning.
 */
enum BmChipKind {
    BM_CHIP_NONE = 0,
    /* The run: the status square, and the pipeline's name in a row's detail. Never among a row's
       chips. */
    BM_CHIP_BUILD = 1,
    /* The branch: a link in a row's detail. Never among a row's chips. */
    BM_CHIP_BRANCH = 2,
    BM_CHIP_PULL_REQUEST = 3,
    BM_CHIP_RETRY = 4,
    BM_CHIP_CANCEL = 5,
    BM_CHIP_COPY_LOG = 6,
    /* The provider icon: the pipeline's own page on that CI service. Clicked like a chip, never
       among a row's chips. */
    BM_CHIP_PIPELINE = 7,
    /* The local checkout of the build's repository, in the file manager. Drawn as the row icon
       registered under "folder" rather than as its label, which is only for the overflow menu. */
    BM_CHIP_OPEN_DIRECTORY = 8,
    /* Downloads the build's artifacts and log, and copies a prompt naming them. Drawn as its
       label, so no glyph has to be registered for it. */
    BM_CHIP_TRIAGE = 9,
    /* The row's name: the source repository. Reported through BmRow.nameLink. */
    BM_CHIP_REPO = 10,
    /* Moves a queued build to the front of its service's queue. Drawn as the row icon registered
       under "run-next". Last among a row's chips rather than beside BM_CHIP_CANCEL, where it
       belongs by what it does, because these numbers are the wire format. */
    BM_CHIP_RUN_NEXT = 11,
    /* Opens GitHub Desktop's clone dialog for a repository with no local checkout. Drawn as the row
       icon registered under "clone", where BM_CHIP_OPEN_DIRECTORY would be: a row has one or the
       other. */
    BM_CHIP_CLONE = 12
};

/*
 * Keep in sync with RowPart.cs. Which part of a row a tooltip belongs to; a renderer draws the
 * cells, so it asks by the part it is drawing. BM_PART_ROW is what the rest of the row says.
 */
enum BmRowPart {
    BM_PART_ROW = 0,
    BM_PART_STATUS = 1,
    BM_PART_NAME = 2,
    BM_PART_DETAIL_ICON = 3,
    BM_PART_PIPELINE = 4,
    BM_PART_BRANCH = 5,
    BM_PART_TIMING = 6
};

/* What one part of a row says on hover. */
typedef struct BmTooltip {
    BmString text;
    /* A BmRowPart. */
    int32_t part;
} BmTooltip;

/*
 * One button on a row, drawn as icon then text, either of which may be empty. Which picture a kind
 * gets is decided on the managed side, so three renderers cannot choose three different ones.
 */
typedef struct BmChip {
    /* What the drop down calls it, in words. Not what the chip draws. */
    BmString label;
    /* What the button does, said in full, for a hover. The one thing most chips say, since most of
       them are only a picture. */
    BmString tooltip;
    /* A name given to bm_set_row_icon, or empty for a chip that is only its text. */
    BmString icon;
    /* Drawn after the icon, or empty for a chip that is only a picture. */
    BmString text;
    /* A BmChipKind. */
    int32_t kind;
} BmChip;

/* One run of a row's detail: plain text, drawn dimmed, or a link, drawn in the link colour. */
typedef struct BmSpan {
    BmString text;
    /* A name given to bm_set_row_icon, drawn before the text at a chip icon's size, or empty. Part
       of the run, so a click on it reports the run's link. The branch carries one, since a space
       alone did not say where a pipeline's name ended and the branch's began. */
    BmString icon;
    /* A BmChipKind a click on the run reports, or BM_CHIP_NONE for plain text. */
    int32_t link;
} BmSpan;

typedef struct BmRow {
    int32_t status;
    int32_t flags;
    /* The first cell, drawn bright, and the second, drawn dimmed. Which string leads is decided
       by the managed side, so no renderer composes its own. detail is the text of the row's spans
       joined, for measuring; the cell is drawn from the spans. */
    BmString name;
    BmString detail;
    /*
     * The row's two marks, each a name given to bm_set_row_icon, or empty for none: nameIcon is
     * drawn before the name and detailIcon at the start of the detail cell. One is the service
     * that ran the build and the other the service hosting its source, and which is which depends
     * on the row: one that broke or is still running leads with its run, and a settled one leads
     * with its project. They are never the same picture, since the row shows both at once.
     *
     * nameIcon is part of the same target as the name, so a click on it reports nameLink;
     * detailIcon reports detailIconLink.
     */
    BmString nameIcon;
    BmString detailIcon;
    BmString timing;
    /*
     * The row's chips: a range into BmScreen.chips. A row without room for all of them draws those
     * that fit, from the left, then an overflow chip in place of the rest, and reports a click on
     * it through BmInput.clickedOverflowRow; the managed side opens the drop down.
     */
    int32_t chipOffset;
    int32_t chipCount;
    /* 0 to 1 while a bar should be drawn, -1 for none. */
    float progress;
    /* A BmChipKind a click on the name reports, drawn in the link colour, or BM_CHIP_NONE. */
    int32_t nameLink;
    /* A BmChipKind a click on detailIcon reports, or BM_CHIP_NONE. */
    int32_t detailIconLink;
    /* A BmChipKind a click on the status square reports, or BM_CHIP_NONE for a square that opens
       nothing, which is a group's. The square is not drawn any differently for it. */
    int32_t statusLink;
    /*
     * The detail in runs, drawn one after another: a range into BmScreen.spans. A click on a link run
     * reports its kind through BmInput.clickedChipRow and clickedChip, as a chip's does.
     */
    int32_t spanOffset;
    int32_t spanCount;
    /* Who broke a failed build, drawn after the timing, or empty for any other row. */
    BmString author;
    /*
     * What each part of the row says on hover: a range into BmScreen.tooltips. A part with no entry
     * falls back to the row's BM_PART_ROW one, so a renderer can ask for any part.
     */
    int32_t tooltipOffset;
    int32_t tooltipCount;
} BmRow;

/* Keep in sync with FieldKind.cs */
enum BmFieldKind {
    /* Drawn as "label: value". A value alone is a line of its own, and a label alone is a heading
       over the fields below it, drawn without the colon. */
    BM_FIELD_LABEL = 0,
    BM_FIELD_CHECKBOX = 1,
    BM_FIELD_TEXT = 2,
    BM_FIELD_PASSWORD = 3,
    BM_FIELD_NUMBER = 4,
    BM_FIELD_SELECT = 5,
    BM_FIELD_BUTTON = 6,
    BM_FIELD_LINK = 7,
    BM_FIELD_LIST_ROW = 8,
    BM_FIELD_EDIT_ROW = 9,
    /* A path, with a Browse button beside the box. Reports an edit when typed in, and a click on
       the same field when browsed. */
    BM_FIELD_DIRECTORY = 10
};

enum BmFieldFlags {
    BM_FIELD_ENABLED = 1 << 0
};

typedef struct BmField {
    int32_t kind;
    int32_t flags;
    BmString id;
    BmString label;
    /* A checkbox carries "true"/"false", a select the chosen option. */
    BmString value;
    /* What a box shows while it is empty, as the toolkit's placeholder. */
    BmString hint;
    /* A standing fact about a text, password, number or directory field, drawn beside its box
       whatever the box holds. Not a hint: a number box is never empty, so a sentence carried as
       its placeholder is never seen. */
    BmString note;
    /* The options of a select: a range into BmScreen.options. */
    int32_t optionOffset;
    int32_t optionCount;
} BmField;

enum BmButtonFlags {
    BM_BUTTON_ENABLED = 1 << 0
};

typedef struct BmButton {
    BmString label;
    /* What it does, for a hover, or empty for a button that needs no explaining. */
    BmString tooltip;
    int32_t flags;
} BmButton;

enum BmMenuFlags {
    /* A line above the item, where the menu moves on to a different kind of item. A flag on the
       item rather than an item of its own, so BmInput.clickedMenuItem stays an index of items. */
    BM_MENU_SEPARATOR_ABOVE = 1 << 0
};

/* One item of the open context menu. */
typedef struct BmMenuItem {
    BmString label;
    int32_t flags;
} BmMenuItem;

/* Keep in sync with Theme.cs. System is resolved by the implementation, which can ask the platform. */
enum BmTheme {
    BM_THEME_SYSTEM = 0,
    BM_THEME_DARK = 1,
    BM_THEME_LIGHT = 2
};

/*
 * Which of BmScreen.lists is which, and what BmInput.list and BmScreen.activeList name. Keep in
 * sync with Pane.cs. The pull requests' rows are composed as builds' are, so a head draws them with
 * the code that draws the builds, differing only where their columns do: they have no bar, their
 * timing is an age no wider than "000d", and the one chip they can carry is the folder.
 */
enum BmListKind {
    BM_LIST_BUILDS = 0,
    BM_LIST_PULL_REQUESTS = 1
};

/* Keep in sync with PaneArrangement.cs. */
enum BmLayout {
    /* The builds alone, drawn as the page was before it had a second list: lists[1] is empty and
       there are no tabs. */
    BM_LAYOUT_SINGLE = 0,
    /* One list at a time, activeList, behind a strip of tabs in place of the header line. */
    BM_LAYOUT_TABS = 1,
    /* Both lists side by side, the builds on the left, each under its tab. The keyboard goes to
       activeList. */
    BM_LAYOUT_SPLIT = 2
};

/*
 * One list of rows: the builds, or the pull requests waiting on the user. rows is the visible slice;
 * totalRows and scrollTop size a scrollbar. Each list keeps its own selection and scroll, and every
 * row index a head reports for it is into its own rows.
 */
typedef struct BmList {
    /* The line over the rows, or what the list's tab counts where it has one. */
    BmString header;
    const BmRow* rows;
    int32_t rowCount;
    int32_t scrollTop;
    int32_t totalRows;
    /* Index into rows of the selected one, or -1 when it is scrolled out of view. */
    int32_t selectedRow;
    /* 1 when there are no rows yet because a connection has not finished its first poll: draw a
       spinner rather than an empty list. */
    int32_t loading;
    /* 1 when any row, in view or not, has a mark before its name, and when any has one leading its
       detail. Room for each is reserved on every row once any row has one; read from the rows in
       view, the columns moved as a row with one scrolled in or out. */
    int32_t nameMarks;
    int32_t detailMarks;
    /* Every distinct first column name across all rows, not only the visible slice, to size the
       column from: nameCount build names, then groupNameCount group names, drawn behind an arrow.
       Then which of those are drawn wider, so each is sized as its row draws it rather than all as
       the widest kind: memberNameCount of the names that are a member's, drawn indented under its
       group, and markedGroupNameCount of the group names whose row carries a mark. */
    const BmString* names;
    int32_t nameCount;
    int32_t groupNameCount;
    int32_t memberNameCount;
    int32_t markedGroupNameCount;
    /* Every distinct detail across all rows, to size that column from. The chips give way to the
       width these want, up to a readable maximum, before the details are cut short. Text only:
       after the detailCount of them come markedDetailCount of those that carry the branch's mark,
       to which its width and gap are added. */
    const BmString* details;
    int32_t detailCount;
    int32_t markedDetailCount;
    /* Every distinct author across all failed builds, to size the author column from. With none the
       column is not drawn. */
    const BmString* authors;
    int32_t authorCount;
    /* What the filter box says on hover while this list has the keyboard. The box carries no label,
       so nothing else says what it matches, and each list's rows say different things. */
    BmString searchTooltip;
    /* What the body says when rowCount is 0, beside the spinner while loading. */
    BmString empty;
} BmList;

/* One list's tab, or in a split window the cell over it. */
typedef struct BmTab {
    /* The list's name, drawn bright on the tab shown. */
    BmString label;
    /* What the list holds, drawn dimmed after the label and cut short first. */
    BmString count;
    /* What a click on the tab does, and its key. */
    BmString tooltip;
    /* 1 when the list holds something waiting on the user, a failure or a review: a mark on the tab,
       since the count is only read once someone looks at it. */
    int32_t attention;
} BmTab;

typedef struct BmScreen {
    const uint8_t* strings;
    int32_t stringsLength;

    int32_t page;
    BmString title;
    BmString status;
    /* The footer in full, for a hover: a connection's error is usually longer than the one line the
       footer has for it. */
    BmString statusTooltip;

    /* The builds page. A BmLayout, and the BmListKind of the list shown behind tabs, or the one the
       keyboard goes to side by side. BM_LIST_BUILDS where the layout is BM_LAYOUT_SINGLE. */
    int32_t layout;
    int32_t activeList;
    /* Indexed by BmListKind. lists[1] is empty and unused where the layout is BM_LAYOUT_SINGLE. */
    BmList lists[2];
    /* Indexed by BmListKind, and unused where the layout is BM_LAYOUT_SINGLE. A click on one is
       reported as BM_KEY_SHOW_BUILDS or BM_KEY_SHOW_PULL_REQUESTS. */
    BmTab tabs[2];
    /*
     * Every visible row's chips, of both lists, which BmRow.chipOffset and chipCount index. Shared
     * rather than one pool a list, so a row's ranges mean the same whichever list it is in.
     */
    const BmChip* chips;
    int32_t chipCount;
    /* Every visible row's detail runs, which BmRow.spanOffset and spanCount index. */
    const BmSpan* spans;
    int32_t spanCount;
    /* Every visible row's tooltips, which BmRow.tooltipOffset and tooltipCount index. */
    const BmTooltip* tooltips;
    int32_t tooltipCount;
    /* The filter box at the right of the builds page's header: its text, shown unless the box is being
       typed in. One box for both lists, which it filters alike. An edit is reported through
       BmInput.changedField as BM_SEARCH_FIELD. */
    BmString search;

    /* The form page. */
    BmString formTitle;
    const BmField* fields;
    int32_t fieldCount;
    const BmString* options;
    int32_t optionCount;

    const BmButton* buttons;
    int32_t buttonCount;

    /* The open context menu, under visible row menuRow of lists[menuList]. menuCount is 0 when none
       is open. */
    const BmMenuItem* menu;
    int32_t menuCount;
    int32_t menuRow;
    /* 1 when the menu is the drop down of menuRow's overflow chip: it hangs under that chip. */
    int32_t menuOverflow;
    /* The BmListKind whose rows menuRow indexes. Side by side, the menu hangs from that list. */
    int32_t menuList;

    /* A BmTheme. */
    int32_t theme;

    /* Bumped by the managed side each time it builds a new screen, and unchanged while it presents
       the same one again. With an unchanged generation, no input and nothing animating, an
       implementation only pumps events: drawing the same screen sixty times a second cost a whole
       frame of layout and drawing each time. */
    int32_t generation;
} BmScreen;

/* Keep in sync with NativeMonitorWindow.Key */
enum BmKey {
    BM_KEY_NONE = 0,
    BM_KEY_SCROLL_UP = 1,
    BM_KEY_SCROLL_DOWN = 2,
    BM_KEY_PAGE_UP = 3,
    BM_KEY_PAGE_DOWN = 4,
    BM_KEY_HOME = 5,
    BM_KEY_END = 6,
    BM_KEY_NEXT_ROW = 7,
    BM_KEY_PREVIOUS_ROW = 8,
    /* Enter on the builds page. */
    BM_KEY_OPEN_BUILD = 9,
    /* Ctrl+R, and Shift+Cmd+R on macOS, where Cmd+R refreshes. Never a key alone: R typed into
       the rows by someone who took the filter box to have the keyboard reran the build. */
    BM_KEY_RETRY = 10,
    /* Ctrl+., and Cmd+. on macOS. */
    BM_KEY_CANCEL_BUILD = 11,
    BM_KEY_REFRESH = 12,
    /* Ctrl+C, and Cmd+C on macOS. */
    BM_KEY_COPY = 13,
    /* Escape on a form page. */
    BM_KEY_BACK = 14,
    /* Escape on the builds page. */
    BM_KEY_HIDE = 15,
    BM_KEY_QUIT = 16,
    /* A click on the footer status, which copies it. */
    BM_KEY_COPY_STATUS = 17,
    /* Ctrl+L, and Cmd+L on macOS. */
    BM_KEY_COPY_LOG = 18,
    /* Ctrl+T, and Cmd+T on macOS. */
    BM_KEY_TRIAGE = 19,
    /* The selected row's context menu: Shift+F10, or the Menu key where there is one. */
    BM_KEY_OPEN_MENU = 20,
    /* Ctrl+Tab, and Ctrl+Shift+Tab: the other list. With two there is no going backwards, so both
       move the same way. */
    BM_KEY_NEXT_LIST = 21,
    /* Ctrl+1, and Cmd+1 on macOS, or a click on the builds' tab. */
    BM_KEY_SHOW_BUILDS = 22,
    /* Ctrl+2, and Cmd+2 on macOS, or a click on the pull requests' tab. */
    BM_KEY_SHOW_PULL_REQUESTS = 23,
    /* Ctrl+A, and Cmd+A on macOS, on the builds page and not in the filter box, which keeps it to
       select its text: every row of the list with the keyboard picked out together. */
    BM_KEY_SELECT_ALL = 24,
    /* Shift and Up or Down on the builds page: the selection moved a row, picking out every row from
       where the picking started to it. */
    BM_KEY_EXTEND_UP = 25,
    BM_KEY_EXTEND_DOWN = 26
};

/* BmInput.clickModifiers: what was held as the button went down. */
enum BmClickModifiers {
    /* Ctrl on Linux, Cmd on macOS: the row is picked out beside those already picked, or put back. */
    BM_CLICK_TOGGLES = 1 << 0,
    /* Shift: every row from where the picking started to this one is picked out. */
    BM_CLICK_EXTENDS = 1 << 1
};

/* BmInput.changedField for an edit of the filter box, which is not one of BmScreen.fields. */
enum BmSearchField {
    BM_SEARCH_FIELD = -2
};

/*
 * Where the window is, measured from the top left of the primary screen with y down, in the units
 * the platform places windows in: pixels on X11, points on macOS. Each head reads back only what it
 * wrote, so the two never have to agree with each other, only with themselves.
 */
typedef struct BmPlacement {
    int32_t x;
    int32_t y;
    int32_t width;
    int32_t height;
    /* The window fills its screen, and x, y, width and height are where a restore goes back to. */
    int32_t maximized;
    /* 0 when there is no placement: before the window was first shown, or for no placement at all. */
    int32_t known;
} BmPlacement;

typedef struct BmInput {
    int32_t key;
    /* Index into BmScreen.buttons, or -1. */
    int32_t clickedButton;
    /* Index into the rows of BmInput.list, or -1. */
    int32_t clickedRow;
    /* A chip, a link in the text, or the provider icon, of a visible row: the row and a BmChipKind. */
    int32_t clickedChipRow;
    int32_t clickedChip;
    /* The overflow chip of a visible row, and the BmChipKind of the first chip it stands in for. */
    int32_t clickedOverflowRow;
    int32_t overflowFrom;
    /*
     * What the pointer is on rather than what it did: the same row and BmChipKind a click there
     * would report, the overflow chip included, or -1 and BM_CHIP_NONE. Reported on every poll for
     * as long as the pointer stays, because it is a state and not an event: the managed side holds
     * the rows still while it is set, so a poll cannot re-sort them out from under a pointer on its
     * way to a chip.
     */
    int32_t hoveredChipRow;
    int32_t hoveredChip;
    int32_t rightClickedRow;
    /* Index into BmScreen.menu, or -1. */
    int32_t clickedMenuItem;
    /* The open menu was dismissed without choosing anything. */
    int32_t menuClosed;
    /*
     * One edit per poll: the field (index into BmScreen.fields, BM_SEARCH_FIELD for the filter box,
     * or -1) and its new UTF-8 value. The buffer belongs to the library and is valid until the next
     * bm_poll_input. A head queues edits and hands over the oldest; a frame is 16 ms, so a burst
     * drains in a few.
     */
    int32_t changedField;
    const uint8_t* changedValue;
    int32_t changedValueLength;
    /* A button, link or list row field that was clicked: index into BmScreen.fields, or -1. */
    int32_t clickedField;
    int32_t scrollDelta;
    /* An absolute first visible row, from a scrollbar, or -1. */
    int32_t scrollTo;
    int32_t closeRequested;
    /* How many rows fit in a list's body, measured from the font that was actually loaded. */
    int32_t rows;
    /*
     * Where the window is now, every poll, rather than when it stopped moving: raylib has no event
     * for the end of a drag. The managed side decides when it has settled. Left as it was while the
     * window is hidden, minimized or full screen, none of which is a place to open at.
     */
    BmPlacement placement;
    /*
     * 1 while the window is minimized, every poll, as a state rather than an event. The managed
     * side then stops the clock rebuilding the screen and idles as it does while hidden, rather than
     * draw a frame a second and pump sixty for a window nobody can see.
     */
    int32_t minimized;
    /*
     * The BmListKind every row index above, scrollDelta and scrollTo refer to, or -1 for
     * BmScreen.activeList. Side by side, a click in a list gives it the keyboard, and the wheel
     * scrolls the list under the pointer without taking the keyboard from the other.
     */
    int32_t list;
    /*
     * How wide the window is in characters of the font that was loaded: its width over the average
     * advance of a to z and A to Z. The managed side lays the lists side by side from a width in
     * these, so a larger font needs a wider window before the two fit.
     */
    int32_t columns;
    /*
     * BmClickModifiers held as clickedRow, clickedChipRow or clickedOverflowRow was clicked, read as
     * the button went down rather than as the poll drains it, by when the key may be up again. With
     * either, the managed side takes a click on a chip or a link as a click on its row, so a head
     * reports the click as it always did and only adds what was held.
     */
    int32_t clickModifiers;
} BmInput;

/*
 * Bumped whenever the structs above change, or what a field means changes, so a stale native
 * library is detected rather than crashed.
 *
 * 24: several rows of either list can be picked out together. BmInput says what was held as a
 * row was clicked, three keys pick out rows, and more than one row can carry BM_ROW_SELECTED.
 *
 * 23: the builds page holds two lists, the builds and the pull requests waiting on the user, laid
 * out alone, behind tabs or side by side. A list's fields left BmScreen for BmList, BmInput says
 * which list it refers to and how many columns wide the window is, and three keys switch lists.
 *
 * 22: the tray left BmScreen, BmInput and bm_tray_set_icon and bm_tray_set_menu_icon for
 * PlatformHeads' platformheads_tray.h, which the macOS library exports beside this, and
 * bm_tray_init no longer makes the item.
 */
#define BM_VERSION 24

/* What bm_on_display_lost calls. */
typedef void (*BmDisplayLost)(void);

/*
 * The Swift implementation imports this header for the struct layouts, because Swift does not
 * guarantee its own, and then defines the entry points itself with @_cdecl.
 */
#ifndef BM_TYPES_ONLY

/*
 * Returns 1 on success. fontTtf may be NULL for a built in font. emojiTtf is merged over it for the
 * marks the text font has no glyph for, and may be NULL; a renderer that draws through the platform
 * rather than its own atlas has no use for it. hidden starts without a visible window.
 *
 * placement is where the window was left, as BmInput.placement reported it, and may be NULL. The
 * window opens there instead of centred at width and height, unless no screen reaches its top edge
 * any more, as after a monitor is unplugged. The Linux head is an X11 client, through XWayland on a
 * Wayland desktop, and a compositor that places X11 windows itself may keep only the size.
 */
BM_API int32_t bm_init(
    int32_t width,
    int32_t height,
    const char* title,
    const uint8_t* fontTtf,
    int32_t fontLength,
    const uint8_t* emojiTtf,
    int32_t emojiLength,
    float fontSize,
    const BmPlacement* placement,
    int32_t hidden);

/*
 * Draws one frame, or pumps events for one frame while hidden, or while the generation, the input
 * and anything animating are all as they were for the last frame drawn. Returns 0 once the window is
 * gone for good.
 */
BM_API int32_t bm_present(const BmScreen* screen);

BM_API void bm_poll_input(BmInput* input);

/* Renders one frame offscreen and writes it to pngPath. Returns 1 on success. */
BM_API int32_t bm_capture(
    const BmScreen* screen,
    int32_t width,
    int32_t height,
    const char* pngPath);

BM_API void bm_set_hidden(int32_t hidden);

BM_API void bm_focus(void);

BM_API void bm_set_clipboard(const char* text);

/*
 * Asks for a directory, starting at start where it names one, and writes the chosen path to buffer
 * as UTF-8 with no terminator. Returns how many bytes it wrote, 0 when the user cancelled, and -1
 * when this implementation has no panel of its own, which is how the managed side learns to go and
 * find a chooser on the desktop instead. Linux answers -1: neither desktop's chooser can be drawn
 * convincingly in Dear ImGui.
 *
 * The panel is modal, so the calling thread is inside this call for as long as the user takes to
 * answer it. An implementation that owns the event loop has to keep pumping it while it waits, or
 * the window behind the panel freezes where it stands, which on macOS is a beachball within a
 * second.
 *
 * bufferLength is past anything the platform can make a path out of, so a path that does not fit
 * is a bug rather than a case, and is reported as a cancel rather than cut short.
 *
 * A bufferLength of 0 is the question without the request: nowhere to put a path means no panel is
 * put up, and the answer is only which kind of implementation this is, 0 or -1. That is how a test
 * finds out without leaving a panel open on a machine nobody is sitting at.
 */
BM_API int32_t bm_pick_directory(const char* start, uint8_t* buffer, int32_t bufferLength);

/*
 * 1 when this library also exports PlatformHeads' tray, platformheads_tray.h, which the macOS one
 * does and PlatformHeads.Mac drives. Linux answers 0: its tray is managed code over D-Bus.
 */
BM_API int32_t bm_tray_available(void);

/*
 * Makes the application a tray app's, before the tray's item is made: an accessory, with no Dock
 * icon, until a window is shown, and its quits answered before then. Returns 1 on success. The
 * item itself is platformheads_tray.h's, made after this, and pumped by bm_present like the window.
 */
BM_API int32_t bm_tray_init(void);

/* A PNG a row can name in BmRow.nameIcon, BmRow.detailIcon or BmSpan.icon, or a chip in
   BmChip.icon. Call after bm_init; a second call for a name replaces it. */
BM_API void bm_set_row_icon(const char* name, const uint8_t* png, int32_t length);

BM_API void bm_shutdown(void);

/*
 * Has lost called once as the connection to the X server is lost, which is how a logoff ends the
 * Linux head: Xlib ends the process with exit(1) as it returns, so it is the one chance to save what
 * a clean exit would have. Called on the thread inside bm_present or bm_poll_input, from inside that
 * call. NULL stops it. macOS calls it at a logout, restart or shutdown, from inside the bm_present
 * that pumped AppKit's quit, and AppKit ends the process as it returns: refused, the quit would
 * cancel the logout. A quit from the Dock is still reported as the app menu's Quit. That came with
 * no bump: the managed side already handed it the same session end on every platform, and either
 * side with the other of a different age does what it did before.
 */
BM_API void bm_on_display_lost(BmDisplayLost lost);

BM_API int32_t bm_version(void);

#endif /* BM_TYPES_ONLY */

#ifdef __cplusplus
}
#endif

#endif

import CBm
import Foundation
import PlatformHeadsMac

/// One frame, copied out of the C structs into Swift values so nothing here outlives the call
/// that handed it over.
struct Frame {
    struct Chip {
        let kind: Int32
        let label: String
        let tooltip: String
        let icon: String
        let text: String
    }

    /// What one part of a row says on hover.
    struct Tooltip {
        let part: Int32
        let text: String
    }

    /// One run of a row's detail: plain text, or a link a click reports as a chip's kind, and the
    /// row icon drawn before it, or empty.
    struct Span {
        let text: String
        let icon: String
        let link: Int32

        var isLink: Bool { link != Int32(BM_CHIP_NONE.rawValue) }
    }

    struct Row {
        let status: Int32
        let flags: Int32
        let name: String
        let nameIcon: String
        let nameLink: Int32
        let statusLink: Int32
        let detail: String
        let spans: [Span]
        let detailIcon: String
        let detailIconLink: Int32
        let timing: String
        let chips: [Chip]
        let progress: Float
        let author: String
        let tooltips: [Tooltip]

        /// What `part` says on hover, falling back to what the row itself says, so a caller can ask
        /// for any part without first checking whether this row has one.
        func tooltip(_ part: BmRowPart) -> String {
            let wanted = Int32(part.rawValue)
            if let found = tooltips.first(where: { $0.part == wanted }) {
                return found.text
            }

            if wanted == Int32(BM_PART_ROW.rawValue) {
                return ""
            }

            return tooltips.first { $0.part == Int32(BM_PART_ROW.rawValue) }?.text ?? ""
        }

        var isGroup: Bool { flags & Int32(BM_ROW_GROUP.rawValue) != 0 }
        var isSelected: Bool { flags & Int32(BM_ROW_SELECTED.rawValue) != 0 }
        var isExpanded: Bool { flags & Int32(BM_ROW_EXPANDED.rawValue) != 0 }
        var isMember: Bool { flags & Int32(BM_ROW_MEMBER.rawValue) != 0 }
        var isNameLink: Bool { nameLink != Int32(BM_CHIP_NONE.rawValue) }
    }

    struct Field {
        let kind: Int32
        let enabled: Bool
        let id: String
        let label: String
        let value: String
        let hint: String
        let note: String
        let options: [String]
    }

    struct Button {
        let label: String
        let tooltip: String
        let enabled: Bool
    }

    /// An item of the open context menu, and whether a line goes above it.
    struct MenuItem {
        let label: String
        let separatorAbove: Bool
    }

    /// One list of rows, the builds or the pull requests, with the texts its columns are sized from.
    struct List {
        let header: String
        let rows: [Row]
        let scrollTop: Int32
        let totalRows: Int32
        let selectedRow: Int32
        let loading: Bool
        /// Whether any row, in view or not, has a mark before its name, and one leading its detail.
        let nameMarks: Bool
        let detailMarks: Bool
        let names: [String]
        let groupNames: [String]
        /// The names that are a member's, the group names whose row carries a mark, and the details
        /// that carry the branch's mark: which of the texts above are drawn wider than the rest.
        let memberNames: [String]
        let markedGroupNames: [String]
        let details: [String]
        let markedDetails: [String]
        let authors: [String]
        let searchTooltip: String
        let empty: String
    }

    /// One list's tab, or in a split window the cell over it.
    struct Tab {
        let label: String
        let count: String
        let tooltip: String
        let attention: Bool
    }

    /// The BmListKind of each list, which is its index in `lists` and `tabs`.
    static let builds = Int(BM_LIST_BUILDS.rawValue)
    static let pullRequests = Int(BM_LIST_PULL_REQUESTS.rawValue)

    let page: Int32
    let title: String
    let status: String
    let statusTooltip: String
    let layout: Int32
    let activeList: Int32
    /// Indexed by BmListKind: the builds, then the pull requests, which is empty where the layout
    /// is single.
    let lists: [List]
    let tabs: [Tab]
    let search: String
    let formTitle: String
    let fields: [Field]
    let buttons: [Button]
    let menu: [MenuItem]
    let menuRow: Int32
    let menuOverflow: Bool
    let menuList: Int
    let theme: Int32

    var isForm: Bool { page == Int32(BM_PAGE_FORM.rawValue) }

    /// The builds alone, drawn as the page was before it had a second list.
    var isSingle: Bool { layout == Int32(BM_LAYOUT_SINGLE.rawValue) }

    var isSplit: Bool { layout == Int32(BM_LAYOUT_SPLIT.rawValue) }

    /// The list shown behind tabs, or the one the keyboard goes to side by side.
    var active: Int {
        !isSingle && activeList == Int32(BM_LIST_PULL_REQUESTS.rawValue) ? Frame.pullRequests : Frame.builds
    }

    /// Whether a list is on screen: the builds alone, the one behind the tab shown, or both.
    func shows(_ kind: Int) -> Bool {
        isSplit || kind == active
    }

    /// A list shown with no rows yet because a connection has not answered, whose spinner turns.
    var spinning: Bool {
        !isForm && lists.indices.contains { shows($0) && lists[$0].rows.isEmpty && lists[$0].loading }
    }

    static func decode(_ pointer: UnsafePointer<BmScreen>) -> Frame {
        let screen = pointer.pointee
        // Checked against the blob, and added in Int: an offset and a length added as Int32 could
        // pass Int32.max and trap. See `StringBlob`.
        let strings = StringBlob(screen.strings, length: screen.stringsLength)

        func text(_ value: BmString) -> String {
            strings.text(offset: value.offset, length: value.length)
        }

        let chips = UnsafeBufferPointer(start: screen.chips, count: Int(screen.chipCount)).map {
            Chip(kind: $0.kind, label: text($0.label), tooltip: text($0.tooltip), icon: text($0.icon), text: text($0.text))
        }

        let tooltips = UnsafeBufferPointer(start: screen.tooltips, count: Int(screen.tooltipCount)).map {
            Tooltip(part: $0.part, text: text($0.text))
        }

        let spans = UnsafeBufferPointer(start: screen.spans, count: Int(screen.spanCount)).map {
            Span(text: text($0.text), icon: text($0.icon), link: $0.link)
        }

        // A list's rows and the texts its columns are sized from. Its rows index the chips, spans and
        // tooltips the two lists share.
        func list(_ source: BmList) -> List {
            let rows = UnsafeBufferPointer(start: source.rows, count: Int(max(0, source.rowCount))).map { row -> Row in
                let start = Int(row.chipOffset)
                let end = min(chips.count, start + Int(row.chipCount))
                let spanStart = Int(row.spanOffset)
                let spanEnd = min(spans.count, spanStart + Int(row.spanCount))
                let tipStart = Int(row.tooltipOffset)
                let tipEnd = min(tooltips.count, tipStart + Int(row.tooltipCount))
                return Row(
                    status: row.status,
                    flags: row.flags,
                    name: text(row.name),
                    nameIcon: text(row.nameIcon),
                    nameLink: row.nameLink,
                    statusLink: row.statusLink,
                    detail: text(row.detail),
                    spans: spanStart >= 0 && spanStart < spanEnd ? Array(spans[spanStart..<spanEnd]) : [],
                    detailIcon: text(row.detailIcon),
                    detailIconLink: row.detailIconLink,
                    timing: text(row.timing),
                    chips: start >= 0 && start < end ? Array(chips[start..<end]) : [],
                    progress: row.progress,
                    author: text(row.author),
                    tooltips: tipStart >= 0 && tipStart < tipEnd ? Array(tooltips[tipStart..<tipEnd]) : [])
            }

            // One run each: the names, the group names, the member names and the marked group
            // names, and the details then the marked ones.
            let nameCount = Int(max(0, source.nameCount))
            let groupNameCount = Int(max(0, source.groupNameCount))
            let memberNameCount = Int(max(0, source.memberNameCount))
            let markedGroupNameCount = Int(max(0, source.markedGroupNameCount))
            let allNames = UnsafeBufferPointer(start: source.names, count: nameCount + groupNameCount + memberNameCount + markedGroupNameCount).map(text)
            let detailCount = Int(max(0, source.detailCount))
            let allDetails = UnsafeBufferPointer(start: source.details, count: detailCount + Int(max(0, source.markedDetailCount))).map(text)
            return List(
                header: text(source.header),
                rows: rows,
                scrollTop: source.scrollTop,
                totalRows: source.totalRows,
                selectedRow: source.selectedRow,
                loading: source.loading != 0,
                nameMarks: source.nameMarks != 0,
                detailMarks: source.detailMarks != 0,
                names: Array(allNames.prefix(nameCount)),
                groupNames: Array(allNames.dropFirst(nameCount).prefix(groupNameCount)),
                memberNames: Array(allNames.dropFirst(nameCount + groupNameCount).prefix(memberNameCount)),
                markedGroupNames: Array(allNames.dropFirst(nameCount + groupNameCount + memberNameCount)),
                details: Array(allDetails.prefix(detailCount)),
                markedDetails: Array(allDetails.dropFirst(detailCount)),
                authors: UnsafeBufferPointer(start: source.authors, count: Int(max(0, source.authorCount))).map(text),
                searchTooltip: text(source.searchTooltip),
                empty: text(source.empty))
        }

        func tab(_ source: BmTab) -> Tab {
            Tab(label: text(source.label), count: text(source.count), tooltip: text(source.tooltip), attention: source.attention != 0)
        }

        let options = UnsafeBufferPointer(start: screen.options, count: Int(screen.optionCount)).map(text)
        let fields = UnsafeBufferPointer(start: screen.fields, count: Int(screen.fieldCount)).map { field -> Field in
            let start = Int(field.optionOffset)
            let end = min(options.count, start + Int(field.optionCount))
            let slice = start >= 0 && start < end ? Array(options[start..<end]) : []
            return Field(
                kind: field.kind,
                enabled: field.flags & Int32(BM_FIELD_ENABLED.rawValue) != 0,
                id: text(field.id),
                label: text(field.label),
                value: text(field.value),
                hint: text(field.hint),
                note: text(field.note),
                options: slice)
        }

        let buttons = UnsafeBufferPointer(start: screen.buttons, count: Int(screen.buttonCount)).map {
            Button(label: text($0.label), tooltip: text($0.tooltip), enabled: $0.flags & Int32(BM_BUTTON_ENABLED.rawValue) != 0)
        }

        let menu = UnsafeBufferPointer(start: screen.menu, count: Int(screen.menuCount)).map {
            MenuItem(label: text($0.label), separatorAbove: $0.flags & Int32(BM_MENU_SEPARATOR_ABOVE.rawValue) != 0)
        }

        // A C array of two is imported as a tuple.
        return Frame(
            page: screen.page,
            title: text(screen.title),
            status: text(screen.status),
            statusTooltip: text(screen.statusTooltip),
            layout: screen.layout,
            activeList: screen.activeList,
            lists: [list(screen.lists.0), list(screen.lists.1)],
            tabs: [tab(screen.tabs.0), tab(screen.tabs.1)],
            search: text(screen.search),
            formTitle: text(screen.formTitle),
            fields: fields,
            buttons: buttons,
            menu: menu,
            menuRow: screen.menuRow,
            menuOverflow: screen.menuOverflow != 0,
            menuList: screen.menuList == Int32(BM_LIST_PULL_REQUESTS.rawValue) ? Frame.pullRequests : Frame.builds,
            theme: screen.theme)
    }
}

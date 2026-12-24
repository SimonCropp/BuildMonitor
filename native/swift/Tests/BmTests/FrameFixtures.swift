import CBm
@testable import Bm

/// Frames as `Frame.decode` would hand them over, holding only what decides where things are drawn
/// and what a click on them reports.
extension Frame {
    /// The builds page.
    static func page(
        _ builds: [Row],
        pullRequests: [Row] = [],
        layout: BmLayout = BM_LAYOUT_SINGLE,
        active: BmListKind = BM_LIST_BUILDS,
        search: String = "") -> Frame {
        make(page: BM_PAGE_BUILDS, builds: builds, pullRequests: pullRequests, layout: layout, active: active, search: search)
    }

    /// A form page, with no fields: only what the view does while one is up is asked about.
    static func form() -> Frame {
        make(page: BM_PAGE_FORM, builds: [], pullRequests: [], layout: BM_LAYOUT_SINGLE, active: BM_LIST_BUILDS, search: "")
    }

    private static func make(
        page: BmPage,
        builds: [Row],
        pullRequests: [Row],
        layout: BmLayout,
        active: BmListKind,
        search: String) -> Frame {
        Frame(
            page: Int32(page.rawValue),
            title: "BuildMonitor",
            status: "3 connections",
            statusTooltip: "",
            layout: Int32(layout.rawValue),
            activeList: Int32(active.rawValue),
            lists: [List.of(builds), List.of(pullRequests)],
            tabs: [
                Tab(label: "Builds", count: "\(builds.count)", tooltip: "", attention: false),
                Tab(label: "Pull requests", count: "\(pullRequests.count)", tooltip: "", attention: false)
            ],
            search: search,
            formTitle: "Options",
            fields: [],
            buttons: [
                Button(label: "Connections", tooltip: "", enabled: true),
                Button(label: "Options", tooltip: "", enabled: true)
            ],
            menu: [],
            menuRow: 0,
            menuOverflow: false,
            menuList: Frame.builds,
            theme: Int32(BM_THEME_DARK.rawValue))
    }
}

extension Frame.List {
    static func of(_ rows: [Frame.Row]) -> Frame.List {
        Frame.List(
            header: "\(rows.count) rows",
            rows: rows,
            scrollTop: 0,
            totalRows: Int32(rows.count),
            selectedRow: -1,
            loading: false,
            nameMarks: false,
            detailMarks: false,
            names: rows.filter { !$0.isGroup }.map(\.name),
            groupNames: rows.filter(\.isGroup).map(\.name),
            memberNames: [],
            markedGroupNames: [],
            details: rows.map(\.detail),
            markedDetails: [],
            authors: [],
            searchTooltip: "",
            empty: "Nothing here")
    }
}

extension Frame.Row {
    /// A build with nothing on its row to click but the row.
    static func plain(_ name: String) -> Frame.Row {
        make(name, flags: 0, link: BM_CHIP_NONE, status: BM_CHIP_NONE, spans: [], chips: [])
    }

    /// A build whose status, name and branch are links, with `chips` after them.
    static func linked(_ name: String, chips: [Frame.Chip] = []) -> Frame.Row {
        make(
            name,
            flags: 0,
            link: BM_CHIP_REPO,
            status: BM_CHIP_BUILD,
            spans: [
                Frame.Span(text: "on ", icon: "", link: Int32(BM_CHIP_NONE.rawValue)),
                Frame.Span(text: "main", icon: "", link: Int32(BM_CHIP_BRANCH.rawValue))
            ],
            chips: chips)
    }

    /// A closed group, whose name is a link behind the arrow that opens it.
    static func group(_ name: String) -> Frame.Row {
        make(name, flags: Int32(BM_ROW_GROUP.rawValue), link: BM_CHIP_REPO, status: BM_CHIP_NONE, spans: [], chips: [])
    }

    private static func make(
        _ name: String,
        flags: Int32,
        link: BmChipKind,
        status: BmChipKind,
        spans: [Frame.Span],
        chips: [Frame.Chip]) -> Frame.Row {
        Frame.Row(
            status: Int32(BM_STATUS_FAILED.rawValue),
            flags: flags,
            name: name,
            nameIcon: "",
            nameLink: Int32(link.rawValue),
            statusLink: Int32(status.rawValue),
            detail: spans.map(\.text).joined(),
            spans: spans,
            detailIcon: "",
            detailIconLink: Int32(BM_CHIP_NONE.rawValue),
            timing: "2m",
            chips: chips,
            progress: -1,
            author: "",
            tooltips: [])
    }
}

extension Frame.Chip {
    /// A chip that draws `text`, as wide as that makes it.
    static func of(_ kind: BmChipKind, _ text: String) -> Frame.Chip {
        Frame.Chip(kind: Int32(kind.rawValue), label: text, tooltip: "", icon: "", text: text)
    }
}

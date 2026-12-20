import AppKit
import CBm
import PlatformHeadsMac

/// The window's content: the builds page and footer drawn by the renderer, with the form view
/// laid over the body while a form page is up, and the filter box over the header while it is not.
final class MonitorView: NSView {
    let renderer: BuildsRenderer
    let form: FormView
    var model: Frame?
    private weak var runtime: Runtime?

    /// Holds the form, so a page with more fields than the body fits scrolls instead of hiding its
    /// last controls behind the footer where they cannot be reached.
    private let formScroll = NSScrollView()

    private let toolTips = ToolTipRegions()

    /// The filter box: a real search field, for the platform's editing. It is pushed the session's
    /// text only while it is not being edited, so a frame never fights the typist.
    private let search = NSSearchField()

    init(renderer: BuildsRenderer, runtime: Runtime, frame: NSRect) {
        self.renderer = renderer
        self.runtime = runtime
        form = FormView(runtime: runtime)
        super.init(frame: frame)
        wantsLayer = true
        formScroll.drawsBackground = false
        formScroll.hasVerticalScroller = true
        formScroll.autohidesScrollers = true
        formScroll.documentView = form
        formScroll.isHidden = true
        addSubview(formScroll)
        search.placeholderString = "Filter"
        search.font = renderer.font
        search.delegate = self
        // The cancel button inside the field empties it without a text change notification.
        search.target = self
        search.action = #selector(searched(_:))
        addSubview(search)
    }

    required init?(coder: NSCoder) {
        nil
    }

    override var isFlipped: Bool {
        true
    }

    override var acceptsFirstResponder: Bool {
        true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext, let model else {
            return
        }

        renderer.draw(model, in: context, size: bounds.size)
        // Here, where the lists were just laid out, rather than only at a present: a resize draws
        // from inside AppKit's own loop with no present, and the builds' scroller, held to the right
        // edge by its autoresizing, slid over the pull requests until the drag ended.
        runtime?.position(model)
        formScroll.isHidden = !model.isForm
        if model.isForm {
            formScroll.frame = renderer.bodyRect
            form.apply(model.fields)
            let visible = formScroll.contentSize
            form.frame.size = NSSize(width: visible.width, height: max(form.contentHeight, visible.height))
        }

        // A form page has no filter box, and a hidden box must not keep the keyboard.
        if model.isForm && search.currentEditor() != nil {
            window?.makeFirstResponder(self)
        }

        search.isHidden = model.isForm
        let searchRect = renderer.searchRect(size: bounds.size)
        if search.frame != searchRect {
            search.frame = searchRect
        }

        if search.currentEditor() == nil && search.stringValue != model.search {
            search.stringValue = model.search
        }

        let searchTooltip = model.lists[model.active].searchTooltip
        search.toolTip = searchTooltip.isEmpty ? nil : searchTooltip
    }

    /// The hover texts of the frame last drawn, as tool tip regions, asked for after every present
    /// because a poll moves the rows under them, and a region left behind would describe the row
    /// that used to be there. Registered again only when they changed: rebuilt on every draw, a
    /// spinner's turns restarted the delay under a resting cursor. See `ToolTipRegions`.
    func refreshToolTips() {
        toolTips.apply(renderer.tips, to: self)
    }

    @objc private func searched(_ sender: NSSearchField) {
        queueSearch()
    }

    private func queueSearch() {
        runtime?.queueEdit(field: Int(BM_SEARCH_FIELD.rawValue), value: search.stringValue)
    }

    override func mouseDown(with event: NSEvent) {
        guard let runtime else {
            return
        }

        let point = convert(event.locationInWindow, from: nil)
        if let index = renderer.buttonRects.firstIndex(where: { $0.contains(point) }) {
            runtime.input.clickedButton = Int32(index)
            return
        }

        if renderer.statusRect.contains(point) {
            runtime.input.key = Int32(BM_KEY_COPY_STATUS.rawValue)
            return
        }

        guard let model, !model.isForm else {
            return
        }

        // A tab reports the key that shows its list, as Cmd+1 and Cmd+2 do, so the session hears a
        // tab the way it hears the keyboard.
        if let tab = renderer.tabRects.first(where: { $0.rect.contains(point) }) {
            runtime.input.key = Int32((tab.list == Frame.pullRequests ? BM_KEY_SHOW_PULL_REQUESTS : BM_KEY_SHOW_BUILDS).rawValue)
            return
        }

        // Command or Shift held as the button went down: the session reads either as picking out
        // rows, a click on a chip or a link included.
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        let modifiers = (flags.contains(.command) ? Int32(BM_CLICK_TOGGLES.rawValue) : 0) |
            (flags.contains(.shift) ? Int32(BM_CLICK_EXTENDS.rawValue) : 0)
        if let hit = renderer.chips.first(where: { $0.rect.contains(point) }) {
            runtime.inList(hit.list, of: model)
            runtime.input.clickModifiers = modifiers
            if hit.overflow {
                runtime.input.clickedOverflowRow = Int32(hit.row)
                runtime.input.overflowFrom = hit.chip
            } else {
                runtime.input.clickedChipRow = Int32(hit.row)
                runtime.input.clickedChip = hit.chip
            }

            return
        }

        // A click on a group toggles it, so the second press of a double click is dropped, or it
        // would close what the first opened.
        if let hit = renderer.rowRects.first(where: { $0.rect.contains(point) }) {
            let rows = model.lists[hit.list].rows
            if !(event.clickCount > 1 && hit.row < rows.count && rows[hit.row].isGroup) {
                runtime.inList(hit.list, of: model)
                runtime.input.clickedRow = Int32(hit.row)
                runtime.input.clickModifiers = modifiers
            }
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let runtime, let model, !model.isForm else {
            return
        }

        let point = convert(event.locationInWindow, from: nil)
        if let hit = renderer.rowRects.first(where: { $0.rect.contains(point) }) {
            runtime.inList(hit.list, of: model)
            runtime.input.rightClickedRow = Int32(hit.row)
        }
    }

    /// The wheel scrolls the list under the pointer, side by side, without taking the keyboard
    /// from the other. Between the two, or over the header or footer, it scrolls neither, as on
    /// Linux: there it would have scrolled whichever had the keyboard, which is not the one the
    /// pointer is beside.
    override func scrollWheel(with event: NSEvent) {
        guard let runtime, let model, !model.isForm else {
            super.scrollWheel(with: event)
            return
        }

        var kind: Int?
        if !model.isSingle {
            let point = convert(event.locationInWindow, from: nil)
            // Its scroller included, which sits past its rows. A list not shown has an empty rect.
            kind = renderer.listRects.firstIndex {
                $0.width > 0 && $0.minX <= point.x && point.x < $0.maxX + runtime.scrollerWidth && $0.minY <= point.y && point.y < $0.maxY
            }
            if kind == nil {
                return
            }
        }

        let before = runtime.input.scrollDelta
        runtime.wheel(event, rowHeight: renderer.rowHeight)
        // Named only once the wheel has turned a whole row, as Linux names it, so a part of a notch
        // does not tell the session which list it was in.
        if let kind, runtime.input.scrollDelta != before {
            runtime.inList(kind, of: model)
        }
    }

    /// Cmd+1 and Cmd+2 from wherever the keyboard is, the filter box included, which is where a key
    /// equivalent reaches the view before the field editor has it: the same text filters both
    /// lists, and the list beside the box is what someone typing a filter wants to see next.
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if let runtime, let model, !model.isForm, let key = listKey(event) {
            runtime.input.key = Int32(key.rawValue)
            return true
        }

        return super.performKeyEquivalent(with: event)
    }

    /// The keys that move between the two lists: Ctrl+Tab, and Ctrl+Shift+Tab, which with two
    /// lists is the same list, Cmd+1 and Cmd+2.
    private func listKey(_ event: NSEvent) -> BmKey? {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if event.keyCode == 48 && flags.contains(.control) {
            return BM_KEY_NEXT_LIST
        }

        guard flags.contains(.command) && !flags.contains(.control) && !flags.contains(.option) else {
            return nil
        }

        switch event.charactersIgnoringModifiers ?? "" {
        case "1": return BM_KEY_SHOW_BUILDS
        case "2": return BM_KEY_SHOW_PULL_REQUESTS
        default: return nil
        }
    }

    override func keyDown(with event: NSEvent) {
        guard let runtime, let model else {
            return
        }

        if !model.isForm, let key = listKey(event) {
            runtime.input.key = Int32(key.rawValue)
            return
        }

        let command = event.modifierFlags.contains(.command)
        let shift = event.modifierFlags.contains(.shift)
        let key: BmKey
        switch event.keyCode {
        // Shift and an arrow picks out rows as it goes, as it does in Finder's lists.
        case 126 where shift && !model.isForm: key = BM_KEY_EXTEND_UP
        case 125 where shift && !model.isForm: key = BM_KEY_EXTEND_DOWN
        case 126: key = BM_KEY_PREVIOUS_ROW
        case 125: key = BM_KEY_NEXT_ROW
        case 116: key = BM_KEY_PAGE_UP
        case 121: key = BM_KEY_PAGE_DOWN
        case 115: key = BM_KEY_HOME
        case 119: key = BM_KEY_END
        case 53: key = model.isForm ? BM_KEY_BACK : BM_KEY_HIDE
        case 36, 76: key = model.isForm ? BM_KEY_NONE : BM_KEY_OPEN_BUILD
        case 96: key = BM_KEY_REFRESH
        // Shift+F10, the keyboard's way to a context menu, as on the other heads.
        case 109 where shift: key = model.isForm ? BM_KEY_NONE : BM_KEY_OPEN_MENU
        default:
            // The characters keep what Shift does, so Shift+Cmd+R reads as "R".
            let characters = event.charactersIgnoringModifiers ?? ""
            if command && characters == "f" && !model.isForm {
                window?.makeFirstResponder(search)
                return
            }

            if command && characters == "q" { key = BM_KEY_QUIT }
            else if command && characters == "c" && !model.isForm { key = BM_KEY_COPY }
            // Only here, with the rows rather than the filter box first responder: the box keeps
            // Cmd+A to select its text.
            else if command && characters == "a" && !model.isForm { key = BM_KEY_SELECT_ALL }
            // Shift+Cmd+R, since Cmd+R refreshes. Never R alone: typed into the rows by someone who
            // took the filter box to have the keyboard, it reran the build.
            else if command && shift && characters.lowercased() == "r" && !model.isForm { key = BM_KEY_RETRY }
            else if command && characters == "r" { key = BM_KEY_REFRESH }
            else if command && characters == "." && !model.isForm { key = BM_KEY_CANCEL_BUILD }
            else if command && characters == "l" && !model.isForm { key = BM_KEY_COPY_LOG }
            else if command && characters == "t" && !model.isForm { key = BM_KEY_TRIAGE }
            else {
                super.keyDown(with: event)
                return
            }
        }

        runtime.input.key = Int32(key.rawValue)
    }
}

extension MonitorView: NSSearchFieldDelegate {
    func controlTextDidChange(_ notification: Notification) {
        queueSearch()
    }

    /// The keys that move through the rows still reach them from the box, so a filter can be typed
    /// and its match opened without leaving it. Escape empties a box with text in it, and only once
    /// it is empty hides the window, as it does from the rows.
    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        guard let runtime else {
            return false
        }

        switch commandSelector {
        case #selector(NSResponder.moveUp(_:)):
            runtime.input.key = Int32(BM_KEY_PREVIOUS_ROW.rawValue)
        case #selector(NSResponder.moveDown(_:)):
            runtime.input.key = Int32(BM_KEY_NEXT_ROW.rawValue)
        case #selector(NSResponder.insertNewline(_:)):
            runtime.input.key = Int32(BM_KEY_OPEN_BUILD.rawValue)
        case #selector(NSResponder.cancelOperation(_:)):
            if search.stringValue.isEmpty {
                runtime.input.key = Int32(BM_KEY_HIDE.rawValue)
            } else {
                search.stringValue = ""
                queueSearch()
            }
        default:
            // Ctrl+Tab, should the field editor take it as a command of its own, a tab to insert or
            // the next control, before it is offered as a key equivalent.
            guard let event = NSApp.currentEvent, event.type == .keyDown, event.keyCode == 48, event.modifierFlags.contains(.control) else {
                return false
            }

            runtime.input.key = Int32(BM_KEY_NEXT_LIST.rawValue)
        }

        return true
    }
}

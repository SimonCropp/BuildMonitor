import AppKit
import CBm
import CoreGraphics
import XCTest
@testable import Bm

/// A `MonitorView` with a frame drawn in it, for tests that hand it an event and read what the next
/// poll would report.
///
/// The view is in a window, since a click is placed in the window's coordinates, but the window is
/// never shown, and the events are handed straight to the view rather than posted, so nothing has
/// to be frontmost and nothing the machine's own mouse does can reach a test.
class MonitorViewTestCase: XCTestCase {
    let runtime = Runtime.shared
    private(set) var renderer: BuildsRenderer!
    private(set) var view: MonitorView!
    private(set) var window: NSWindow!
    private var responder: SilentResponder!

    /// The filter box, which the view keeps to itself.
    var search: NSSearchField {
        view.subviews.compactMap { $0 as? NSSearchField }.first!
    }

    override func setUpWithError() throws {
        try super.setUpWithError()
        // Before AppKit is touched, as in DirectoryPanelTests: with no window server, making a
        // window ends the process rather than failing the test.
        try XCTSkipIf(
            CGSessionCopyCurrentDictionary() == nil,
            "No window server session to make a window in.")
        _ = NSApplication.shared

        let bounds = NSRect(x: 0, y: 0, width: 1000, height: 640)
        renderer = BuildsRenderer(fontData: nil, size: 14)
        view = MonitorView(renderer: renderer, runtime: runtime, frame: bounds)
        window = NSWindow(contentRect: bounds, styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = view
        responder = SilentResponder()
        view.nextResponder = responder

        // The runtime is the process's, so what another test left in it goes first: the input, the
        // edits still queued, and the part of a notch a trackpad had turned.
        runtime.wheel(WheelEvent(), rowHeight: renderer.rowHeight)
        while takeEdit() != nil {
        }

        runtime.resetInput()
    }

    override func tearDownWithError() throws {
        // Unowned, so cleared before the responder goes.
        view?.nextResponder = nil
        window = nil
        view = nil
        renderer = nil
        responder = nil
        try super.tearDownWithError()
    }

    /// Draws a frame as the window would, which is what places everything a click is tested against.
    func show(_ frame: Frame) {
        view.model = frame
        let context = CGContext(
            data: nil,
            width: Int(view.bounds.width),
            height: Int(view.bounds.height),
            bitsPerComponent: 8,
            bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: true)
        view.draw(view.bounds)
        NSGraphicsContext.restoreGraphicsState()
    }

    /// The key the view reports for one pressed over the rows. `keyCode` is one of Carbon's kVK
    /// constants, which name the numbers the view switches on.
    func press(_ keyCode: Int, _ characters: String = "", _ flags: NSEvent.ModifierFlags = []) -> BmKey {
        runtime.resetInput()
        view.keyDown(with: keyEvent(keyCode, characters, flags))
        return reportedKey
    }

    /// The same key offered as a key equivalent, which reaches the view wherever the keyboard is,
    /// and whether the view took it.
    func offer(_ keyCode: Int, _ characters: String = "", _ flags: NSEvent.ModifierFlags = []) -> (taken: Bool, key: BmKey) {
        runtime.resetInput()
        let taken = view.performKeyEquivalent(with: keyEvent(keyCode, characters, flags))
        return (taken, reportedKey)
    }

    var reportedKey: BmKey {
        BmKey(rawValue: UInt32(runtime.input.key))
    }

    func click(_ point: CGPoint, _ flags: NSEvent.ModifierFlags = [], count: Int = 1) {
        runtime.resetInput()
        view.mouseDown(with: mouseEvent(.leftMouseDown, point, flags, count: count))
    }

    func rightClick(_ point: CGPoint) {
        runtime.resetInput()
        view.rightMouseDown(with: mouseEvent(.rightMouseDown, point, [], count: 1))
    }

    /// The wheel or, where `precise`, a trackpad, turned with the pointer at `point`. Added to what
    /// the input already holds, as several are between two polls.
    func turn(_ deltaY: CGFloat, at point: CGPoint, precise: Bool = false) {
        let event = WheelEvent()
        event.deltaPoints = deltaY
        event.isPrecise = precise
        event.location = view.convert(point, to: nil)
        view.scrollWheel(with: event)
    }

    /// The oldest edit still queued, as a poll hands it over.
    func takeEdit() -> (field: Int32, value: String)? {
        runtime.input.changedField = -1
        runtime.drainEdit()
        guard runtime.input.changedField != -1 else {
            return nil
        }

        let value = UnsafeBufferPointer(start: runtime.input.changedValue, count: Int(runtime.input.changedValueLength))
        return (runtime.input.changedField, String(decoding: value, as: UTF8.self))
    }

    /// Where a row was drawn, its middle. Only a click on a row with nothing else to click there
    /// lands on the row itself.
    func rowPoint(_ row: Int, in list: Int = Frame.builds) throws -> CGPoint {
        centre(try XCTUnwrap(renderer.rowRect(list: list, row: row), "Row \(row) was not drawn."))
    }

    /// Where a chip, or a link reported as one, was drawn.
    func chipRect(_ kind: BmChipKind, row: Int, in list: Int = Frame.builds) throws -> CGRect {
        let hit = renderer.chips.first { $0.list == list && $0.row == row && $0.chip == Int32(kind.rawValue) }
        return try XCTUnwrap(hit, "Nothing in row \(row) reports \(kind).").rect
    }

    func centre(_ rect: CGRect) -> CGPoint {
        CGPoint(x: rect.midX, y: rect.midY)
    }

    private func keyEvent(_ keyCode: Int, _ characters: String, _ flags: NSEvent.ModifierFlags) -> NSEvent {
        NSEvent.keyEvent(
            with: .keyDown,
            location: .zero,
            modifierFlags: flags,
            timestamp: 0,
            windowNumber: window.windowNumber,
            context: nil,
            characters: characters,
            charactersIgnoringModifiers: characters,
            isARepeat: false,
            keyCode: UInt16(keyCode))!
    }

    private func mouseEvent(_ type: NSEvent.EventType, _ point: CGPoint, _ flags: NSEvent.ModifierFlags, count: Int) -> NSEvent {
        NSEvent.mouseEvent(
            with: type,
            location: view.convert(point, to: nil),
            modifierFlags: flags,
            timestamp: 0,
            windowNumber: window.windowNumber,
            context: nil,
            eventNumber: 0,
            clickCount: count,
            pressure: 1)!
    }
}

import AppKit
import CBm
import XCTest
@testable import Bm

/// What the filter box does with a key while it has the keyboard, which AppKit hands its delegate as
/// the command the key stands for.
final class FilterBoxTests: MonitorViewTestCase {
    /// A filter can be typed and its match opened without leaving the box.
    func testTheKeysThatMoveThroughTheRowsStillReachThem() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(command(#selector(NSResponder.moveUp(_:))), BM_KEY_PREVIOUS_ROW)
        XCTAssertEqual(command(#selector(NSResponder.moveDown(_:))), BM_KEY_NEXT_ROW)
        XCTAssertEqual(command(#selector(NSResponder.insertNewline(_:))), BM_KEY_OPEN_BUILD)
    }

    func testEscapeEmptiesABoxWithTextInItRatherThanHiding() throws {
        show(.page([.plain("Verify")], search: "ver"))
        XCTAssertEqual(search.stringValue, "ver")

        XCTAssertEqual(command(#selector(NSResponder.cancelOperation(_:))), BM_KEY_NONE)
        XCTAssertEqual(search.stringValue, "")

        let edit = try XCTUnwrap(takeEdit())
        XCTAssertEqual(edit.field, Int32(BM_SEARCH_FIELD.rawValue))
        XCTAssertEqual(edit.value, "")
    }

    func testEscapeInAnEmptyBoxHides() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(command(#selector(NSResponder.cancelOperation(_:))), BM_KEY_HIDE)
        XCTAssertNil(takeEdit())
    }

    /// Taken, it would be a key that does nothing in the box.
    func testAKeyThatEditsTheTextIsLeftToTheBox() {
        show(.page([.plain("Verify")], search: "ver"))

        XCTAssertNil(command(#selector(NSResponder.deleteBackward(_:))))
        XCTAssertEqual(reportedKey, BM_KEY_NONE)
    }

    func testTypingReportsTheText() throws {
        show(.page([.plain("Verify")]))
        search.stringValue = "k\u{00F3}d"
        view.controlTextDidChange(Notification(name: NSControl.textDidChangeNotification, object: search))

        let edit = try XCTUnwrap(takeEdit())
        XCTAssertEqual(edit.field, Int32(BM_SEARCH_FIELD.rawValue))
        XCTAssertEqual(edit.value, "k\u{00F3}d")
        XCTAssertNil(takeEdit())
    }

    /// The button inside the box empties it and sends its action, with no text change to go with it.
    func testTheClearButtonReportsTheEmptiedText() throws {
        show(.page([.plain("Verify")], search: "ver"))
        search.stringValue = ""
        XCTAssertTrue(search.sendAction(search.action, to: search.target))

        let edit = try XCTUnwrap(takeEdit())
        XCTAssertEqual(edit.field, Int32(BM_SEARCH_FIELD.rawValue))
        XCTAssertEqual(edit.value, "")
    }

    /// The key the view reports for a command, or nil where it leaves the command to the box.
    private func command(_ selector: Selector) -> BmKey? {
        runtime.resetInput()
        return view.control(search, textView: NSTextView(), doCommandBy: selector) ? reportedKey : nil
    }
}

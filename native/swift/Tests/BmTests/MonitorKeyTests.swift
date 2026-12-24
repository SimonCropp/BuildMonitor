import AppKit
import Carbon.HIToolbox
import CBm
import XCTest
@testable import Bm

/// Which key the view reports for one pressed over the rows, or over a form page.
final class MonitorKeyTests: MonitorViewTestCase {
    func testKeysThatNeedNothingHeld() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_UpArrow), BM_KEY_PREVIOUS_ROW)
        XCTAssertEqual(press(kVK_DownArrow), BM_KEY_NEXT_ROW)
        XCTAssertEqual(press(kVK_PageUp), BM_KEY_PAGE_UP)
        XCTAssertEqual(press(kVK_PageDown), BM_KEY_PAGE_DOWN)
        XCTAssertEqual(press(kVK_Home), BM_KEY_HOME)
        XCTAssertEqual(press(kVK_End), BM_KEY_END)
        XCTAssertEqual(press(kVK_Return), BM_KEY_OPEN_BUILD)
        XCTAssertEqual(press(kVK_ANSI_KeypadEnter), BM_KEY_OPEN_BUILD)
        XCTAssertEqual(press(kVK_Escape), BM_KEY_HIDE)
        XCTAssertEqual(press(kVK_F5), BM_KEY_REFRESH)
    }

    func testCommandAndALetter() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_ANSI_A, "a", .command), BM_KEY_SELECT_ALL)
        XCTAssertEqual(press(kVK_ANSI_C, "c", .command), BM_KEY_COPY)
        XCTAssertEqual(press(kVK_ANSI_L, "l", .command), BM_KEY_COPY_LOG)
        XCTAssertEqual(press(kVK_ANSI_Q, "q", .command), BM_KEY_QUIT)
        XCTAssertEqual(press(kVK_ANSI_T, "t", .command), BM_KEY_TRIAGE)
        XCTAssertEqual(press(kVK_ANSI_Period, ".", .command), BM_KEY_CANCEL_BUILD)
    }

    /// The two that share a letter, where Shift is all that tells looking at a build from running it
    /// again.
    func testShiftIsWhatMakesRefreshARetry() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_ANSI_R, "r", .command), BM_KEY_REFRESH)
        XCTAssertEqual(press(kVK_ANSI_R, "R", [.command, .shift]), BM_KEY_RETRY)
    }

    /// Someone who takes the filter box to have the keyboard types into the rows. R did rerun the
    /// build, and each of these would do as much.
    func testALetterAloneDoesNothing() {
        show(.page([.plain("Verify")]))

        let letters = [
            (kVK_ANSI_A, "a"),
            (kVK_ANSI_C, "c"),
            (kVK_ANSI_F, "f"),
            (kVK_ANSI_L, "l"),
            (kVK_ANSI_Q, "q"),
            (kVK_ANSI_R, "r"),
            (kVK_ANSI_T, "t"),
            (kVK_ANSI_Period, "."),
            (kVK_ANSI_1, "1"),
            (kVK_ANSI_2, "2")
        ]
        for (keyCode, characters) in letters {
            XCTAssertEqual(press(keyCode, characters), BM_KEY_NONE, characters)
        }

        XCTAssertEqual(press(kVK_ANSI_R, "R", .shift), BM_KEY_NONE)
    }

    func testShiftAndAnArrowPicksOutRows() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_UpArrow, "", .shift), BM_KEY_EXTEND_UP)
        XCTAssertEqual(press(kVK_DownArrow, "", .shift), BM_KEY_EXTEND_DOWN)
    }

    func testTheMenuKeyNeedsShift() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_F10, "", .shift), BM_KEY_OPEN_MENU)
        XCTAssertEqual(press(kVK_F10), BM_KEY_NONE)
    }

    /// Pressed over the rows, and offered as a key equivalent, which is how they arrive while the
    /// filter box has the keyboard.
    func testTheKeysBetweenTheTwoLists() {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_TABS))

        let keys: [(keyCode: Int, characters: String, flags: NSEvent.ModifierFlags, expected: BmKey)] = [
            (kVK_Tab, "\t", .control, BM_KEY_NEXT_LIST),
            (kVK_Tab, "\t", [.control, .shift], BM_KEY_NEXT_LIST),
            (kVK_ANSI_1, "1", .command, BM_KEY_SHOW_BUILDS),
            (kVK_ANSI_2, "2", .command, BM_KEY_SHOW_PULL_REQUESTS)
        ]
        for key in keys {
            XCTAssertEqual(press(key.keyCode, key.characters, key.flags), key.expected)

            let offered = offer(key.keyCode, key.characters, key.flags)
            XCTAssertTrue(offered.taken)
            XCTAssertEqual(offered.key, key.expected)
        }
    }

    /// A key equivalent the view takes is one nothing else is offered, the menu bar included.
    func testAKeyEquivalentThatIsNotOneOfThoseIsLeftAlone() {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_TABS))

        let keys: [(keyCode: Int, characters: String, flags: NSEvent.ModifierFlags)] = [
            (kVK_Tab, "\t", []),
            (kVK_ANSI_1, "1", [.command, .option]),
            (kVK_ANSI_1, "1", [.command, .control]),
            (kVK_ANSI_3, "3", .command),
            (kVK_ANSI_R, "r", .command)
        ]
        for key in keys {
            let offered = offer(key.keyCode, key.characters, key.flags)
            XCTAssertFalse(offered.taken, key.characters)
            XCTAssertEqual(offered.key, BM_KEY_NONE, key.characters)
        }
    }

    func testAFormKeepsTheKeysThatStillMeanSomething() {
        show(.form())

        XCTAssertEqual(press(kVK_Escape), BM_KEY_BACK)
        XCTAssertEqual(press(kVK_F5), BM_KEY_REFRESH)
        XCTAssertEqual(press(kVK_ANSI_R, "r", .command), BM_KEY_REFRESH)
        XCTAssertEqual(press(kVK_ANSI_Q, "q", .command), BM_KEY_QUIT)
        // With no rows to pick out, Shift leaves an arrow what it was.
        XCTAssertEqual(press(kVK_UpArrow, "", .shift), BM_KEY_PREVIOUS_ROW)
        XCTAssertEqual(press(kVK_DownArrow, "", .shift), BM_KEY_NEXT_ROW)
    }

    /// The rows are still there behind a form, and none of what acts on them may reach a build that
    /// is not on screen.
    func testAFormHasNoneOfTheKeysThatActOnRows() {
        show(.form())

        let keys: [(keyCode: Int, characters: String, flags: NSEvent.ModifierFlags)] = [
            (kVK_Return, "\r", []),
            (kVK_ANSI_KeypadEnter, "\u{3}", []),
            (kVK_F10, "", .shift),
            (kVK_ANSI_A, "a", .command),
            (kVK_ANSI_C, "c", .command),
            (kVK_ANSI_L, "l", .command),
            (kVK_ANSI_R, "R", [.command, .shift]),
            (kVK_ANSI_T, "t", .command),
            (kVK_ANSI_Period, ".", .command),
            (kVK_Tab, "\t", .control),
            (kVK_ANSI_1, "1", .command),
            (kVK_ANSI_2, "2", .command)
        ]
        for key in keys {
            XCTAssertEqual(press(key.keyCode, key.characters, key.flags), BM_KEY_NONE, "\(key)")

            let offered = offer(key.keyCode, key.characters, key.flags)
            XCTAssertFalse(offered.taken, "\(key)")
            XCTAssertEqual(offered.key, BM_KEY_NONE, "\(key)")
        }
    }

    func testCommandFTakesTheKeyboardToTheFilterBox() {
        show(.page([.plain("Verify")]))

        XCTAssertEqual(press(kVK_ANSI_F, "f", .command), BM_KEY_NONE)
        XCTAssertNotNil(search.currentEditor())
    }

    func testCommandFLeavesAFormsKeyboardWhereItIs() {
        show(.form())

        XCTAssertEqual(press(kVK_ANSI_F, "f", .command), BM_KEY_NONE)
        XCTAssertNil(search.currentEditor())
    }

    func testNothingIsReportedBeforeTheFirstFrame() {
        XCTAssertEqual(press(kVK_DownArrow), BM_KEY_NONE)
        XCTAssertEqual(offer(kVK_ANSI_1, "1", .command).key, BM_KEY_NONE)
    }
}

import AppKit
import CBm
import XCTest
@testable import Bm

/// Which way the wheel scrolls, and which list. What a notch of it is, is PlatformHeads'
/// `WheelNotches`, and tested there.
final class MonitorWheelTests: MonitorViewTestCase {
    /// AppKit counts a turn up the screen and the ABI counts one down the rows.
    func testDownTheRowsIsPositive() throws {
        show(.page([.plain("Verify")]))
        let row = try rowPoint(0)

        turn(-1, at: row)
        XCTAssertEqual(runtime.input.scrollDelta, 1)

        turn(-1, at: row)
        XCTAssertEqual(runtime.input.scrollDelta, 2)

        turn(1, at: row)
        XCTAssertEqual(runtime.input.scrollDelta, 1)
        // The builds alone, so there is no other list it could have been.
        XCTAssertEqual(runtime.input.list, -1)
    }

    /// A trackpad moves in points, and a row's height of them is a row.
    func testATrackpadScrollsARowForARowsHeight() throws {
        show(.page([.plain("Verify")]))
        let row = try rowPoint(0)

        turn(-renderer.rowHeight / 2, at: row, precise: true)
        XCTAssertEqual(runtime.input.scrollDelta, 0)

        turn(-renderer.rowHeight / 2, at: row, precise: true)
        XCTAssertEqual(runtime.input.scrollDelta, 1)
    }

    /// The list under the pointer, which need not be the one with the keyboard.
    func testSideBySideItIsTheListUnderThePointer() throws {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_SPLIT, active: BM_LIST_BUILDS))

        for list in [Frame.builds, Frame.pullRequests] {
            runtime.resetInput()
            // Past the last row, which is still the list.
            let area = renderer.listRects[list]
            turn(-1, at: CGPoint(x: area.midX, y: area.maxY - 1))

            XCTAssertEqual(runtime.input.scrollDelta, 1)
            XCTAssertEqual(runtime.input.list, Int32(list))
        }
    }

    func testBehindTabsItIsTheListShown() throws {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_TABS, active: BM_LIST_PULL_REQUESTS))
        turn(-1, at: try rowPoint(0, in: Frame.pullRequests))

        XCTAssertEqual(runtime.input.scrollDelta, 1)
        XCTAssertEqual(runtime.input.list, Int32(Frame.pullRequests))
    }

    /// It would otherwise scroll whichever list has the keyboard, which is not the one the pointer
    /// is beside.
    func testBetweenTheListsOrOffThemItScrollsNeither() {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_SPLIT))
        let builds = renderer.listRects[Frame.builds]
        let pullRequests = renderer.listRects[Frame.pullRequests]
        let points = [
            CGPoint(x: (builds.maxX + pullRequests.minX) / 2, y: builds.midY),
            CGPoint(x: builds.midX, y: renderer.headerHeight / 2),
            CGPoint(x: builds.midX, y: view.bounds.height - renderer.footerHeight / 2)
        ]
        for point in points {
            turn(-1, at: point)

            XCTAssertEqual(runtime.input.scrollDelta, 0, "\(point)")
            XCTAssertEqual(runtime.input.list, -1, "\(point)")
        }
    }

    /// Named any sooner, a finger resting on the trackpad tells the session about a list that did
    /// not move.
    func testAListIsNamedOnlyOnceARowHasTurned() throws {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: BM_LAYOUT_SPLIT))
        let row = try rowPoint(0, in: Frame.pullRequests)

        turn(-renderer.rowHeight / 2, at: row, precise: true)
        XCTAssertEqual(runtime.input.list, -1)

        turn(-renderer.rowHeight / 2, at: row, precise: true)
        XCTAssertEqual(runtime.input.list, Int32(Frame.pullRequests))
    }

    /// The fields scroll in a view of their own, laid over this one.
    func testAFormIsNotScrolled() {
        show(.form())
        turn(-1, at: CGPoint(x: view.bounds.midX, y: view.bounds.midY))

        XCTAssertEqual(runtime.input.scrollDelta, 0)
    }
}

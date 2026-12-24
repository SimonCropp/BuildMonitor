import AppKit
import CBm
import XCTest
@testable import Bm

/// What the view reports for a click, by what the last frame drew under it.
final class MonitorClickTests: MonitorViewTestCase {
    private let noChip = Int32(BM_CHIP_NONE.rawValue)

    func testARow() throws {
        show(.page([.plain("Verify"), .plain("DiffEngine")]))
        click(try rowPoint(1))

        XCTAssertEqual(runtime.input.clickedRow, 1)
        XCTAssertEqual(runtime.input.clickModifiers, 0)
        XCTAssertEqual(runtime.input.clickedChipRow, -1)
        // The builds alone, so every index is theirs.
        XCTAssertEqual(runtime.input.list, -1)
    }

    func testBelowTheLastRowIsNothing() throws {
        show(.page([.plain("Verify")]))
        let row = try XCTUnwrap(renderer.rowRect(list: Frame.builds, row: 0))
        click(CGPoint(x: row.midX, y: row.maxY + 1))

        XCTAssertEqual(runtime.input.clickedRow, -1)
    }

    /// Every part of a row that opens something reports what it opens, and not the row under it,
    /// which would move the selection as well.
    func testEachLinkAndChipOfARow() throws {
        show(.page([.plain("DiffEngine"), .linked("Verify", chips: [.of(BM_CHIP_RETRY, "Retry"), .of(BM_CHIP_COPY_LOG, "Log")])]))

        for kind in [BM_CHIP_BUILD, BM_CHIP_REPO, BM_CHIP_BRANCH, BM_CHIP_RETRY, BM_CHIP_COPY_LOG] {
            click(centre(try chipRect(kind, row: 1)))

            XCTAssertEqual(runtime.input.clickedChipRow, 1, "\(kind)")
            XCTAssertEqual(runtime.input.clickedChip, Int32(kind.rawValue), "\(kind)")
            XCTAssertEqual(runtime.input.clickedRow, -1, "\(kind)")
            XCTAssertEqual(runtime.input.clickedOverflowRow, -1, "\(kind)")
        }
    }

    func testBesideALinkIsTheRow() throws {
        show(.page([.linked("Verify")]))
        let name = try chipRect(BM_CHIP_REPO, row: 0)
        click(CGPoint(x: name.maxX + 3, y: name.midY))

        XCTAssertEqual(runtime.input.clickedRow, 0)
        XCTAssertEqual(runtime.input.clickedChipRow, -1)
    }

    /// The chip that stands in for those there was no room for says which was the first of them, so
    /// the drop down it opens holds the rest.
    func testTheOverflowChip() throws {
        let wide = String(repeating: "x", count: 60)
        show(.page([.linked("Verify", chips: [.of(BM_CHIP_RETRY, "Retry"), .of(BM_CHIP_COPY_LOG, wide)])]))
        click(centre(try chipRect(BM_CHIP_COPY_LOG, row: 0)))

        XCTAssertEqual(runtime.input.clickedOverflowRow, 0)
        XCTAssertEqual(runtime.input.overflowFrom, Int32(BM_CHIP_COPY_LOG.rawValue))
        XCTAssertEqual(runtime.input.clickedChipRow, -1)
        XCTAssertEqual(runtime.input.clickedChip, noChip)
        XCTAssertEqual(runtime.input.clickedRow, -1)
    }

    func testWhatWasHeld() throws {
        show(.page([.linked("Verify"), .plain("DiffEngine")]))
        let row = try rowPoint(1)
        let link = centre(try chipRect(BM_CHIP_REPO, row: 0))
        let toggles = Int32(BM_CLICK_TOGGLES.rawValue)
        let extends = Int32(BM_CLICK_EXTENDS.rawValue)

        // A link as well as a row: the session takes either as picking the row out.
        for point in [row, link] {
            click(point, .command)
            XCTAssertEqual(runtime.input.clickModifiers, toggles)

            click(point, .shift)
            XCTAssertEqual(runtime.input.clickModifiers, extends)

            click(point, [.command, .shift])
            XCTAssertEqual(runtime.input.clickModifiers, toggles | extends)

            click(point, .option)
            XCTAssertEqual(runtime.input.clickModifiers, 0)
        }
    }

    /// The second press of a double click closed the group that the first had opened.
    func testTheSecondPressOnAGroupIsDropped() throws {
        show(.page([.group("SimonCropp"), .plain("Verify")]))
        let group = try chipRect(BM_CHIP_REPO, row: 0)
        let beside = CGPoint(x: group.maxX + 3, y: group.midY)

        click(beside)
        XCTAssertEqual(runtime.input.clickedRow, 0)

        click(beside, count: 2)
        XCTAssertEqual(runtime.input.clickedRow, -1)

        // Only a group is opened and closed, so a build's is a click like any other.
        click(try rowPoint(1), count: 2)
        XCTAssertEqual(runtime.input.clickedRow, 1)
    }

    /// The arrow is drawn before the name and is no part of its link, which left a closed group with
    /// no way to open it.
    func testAGroupsArrowIsTheRowRatherThanItsLink() throws {
        show(.page([.group("SimonCropp")]))
        let name = try chipRect(BM_CHIP_REPO, row: 0)
        click(CGPoint(x: name.minX - 4, y: name.midY))

        XCTAssertEqual(runtime.input.clickedRow, 0)
        XCTAssertEqual(runtime.input.clickedChipRow, -1)
    }

    func testARowSaysWhichListItIsIn() throws {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix"), .linked("Add")], layout: BM_LAYOUT_SPLIT))

        click(try rowPoint(0, in: Frame.builds))
        XCTAssertEqual(runtime.input.clickedRow, 0)
        XCTAssertEqual(runtime.input.list, Int32(Frame.builds))

        click(try rowPoint(0, in: Frame.pullRequests))
        XCTAssertEqual(runtime.input.clickedRow, 0)
        XCTAssertEqual(runtime.input.list, Int32(Frame.pullRequests))

        click(centre(try chipRect(BM_CHIP_REPO, row: 1, in: Frame.pullRequests)))
        XCTAssertEqual(runtime.input.clickedChipRow, 1)
        XCTAssertEqual(runtime.input.list, Int32(Frame.pullRequests))
    }

    /// As the key that shows its list, so the session hears a tab the way it hears the keyboard.
    func testATab() throws {
        for layout in [BM_LAYOUT_TABS, BM_LAYOUT_SPLIT] {
            show(.page([.plain("Verify")], pullRequests: [.plain("Fix")], layout: layout))

            for (list, key) in [(Frame.builds, BM_KEY_SHOW_BUILDS), (Frame.pullRequests, BM_KEY_SHOW_PULL_REQUESTS)] {
                let tab = try XCTUnwrap(renderer.tabRects.first { $0.list == list })
                click(centre(tab.rect))

                XCTAssertEqual(reportedKey, key)
                XCTAssertEqual(runtime.input.clickedRow, -1)
            }
        }
    }

    /// Under every page, a form's included, where they are Save and Cancel.
    func testTheFooter() {
        for frame in [Frame.page([.plain("Verify")]), Frame.form()] {
            show(frame)
            XCTAssertEqual(renderer.buttonRects.count, 2)

            for (index, button) in renderer.buttonRects.enumerated() {
                click(centre(button))
                XCTAssertEqual(runtime.input.clickedButton, Int32(index))
                XCTAssertEqual(reportedKey, BM_KEY_NONE)
            }

            click(centre(renderer.statusRect))
            XCTAssertEqual(reportedKey, BM_KEY_COPY_STATUS)
            XCTAssertEqual(runtime.input.clickedButton, -1)
        }
    }

    /// The row whole, its chips and links included: there is nothing else for the menu to be of.
    func testARightClickIsAlwaysOfTheRow() throws {
        show(.page([.plain("Verify")], pullRequests: [.plain("Fix"), .linked("Add")], layout: BM_LAYOUT_SPLIT))

        for point in [try rowPoint(1, in: Frame.pullRequests), centre(try chipRect(BM_CHIP_REPO, row: 1, in: Frame.pullRequests))] {
            rightClick(point)

            XCTAssertEqual(runtime.input.rightClickedRow, 1)
            XCTAssertEqual(runtime.input.list, Int32(Frame.pullRequests))
            XCTAssertEqual(runtime.input.clickedRow, -1)
            XCTAssertEqual(runtime.input.clickedChipRow, -1)
        }
    }

    /// The page a form replaced had a row here.
    func testAFormHasNoRows() throws {
        show(.page([.plain("Verify")]))
        let row = try rowPoint(0)
        show(.form())

        click(row)
        XCTAssertEqual(runtime.input.clickedRow, -1)

        rightClick(row)
        XCTAssertEqual(runtime.input.rightClickedRow, -1)
    }
}

import AppKit

/// A turn of the wheel, saying only what the view asks of one. NSEvent has no way to make a scroll
/// event, and one made from a CGEvent is placed on the screen rather than in a window.
final class WheelEvent: NSEvent {
    var deltaPoints: CGFloat = 0
    var isPrecise = false
    var location = NSPoint.zero

    override var type: NSEvent.EventType {
        .scrollWheel
    }

    override var locationInWindow: NSPoint {
        location
    }

    override var scrollingDeltaY: CGFloat {
        deltaPoints
    }

    override var hasPreciseScrollingDeltas: Bool {
        isPrecise
    }
}

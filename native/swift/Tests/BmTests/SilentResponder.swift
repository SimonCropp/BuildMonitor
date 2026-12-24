import AppKit

/// Stands behind the view for what it does not handle and passes on. The window would beep at a key
/// nothing took.
final class SilentResponder: NSResponder {
    override func keyDown(with event: NSEvent) {
    }

    override func scrollWheel(with event: NSEvent) {
    }
}

// swift-tools-version: 5.9
import PackageDescription

// The product name decides the file name: SwiftPM emits lib<product>.dylib, which is what
// NativeResolver probes for. Nothing else here may rename it.
let package = Package(
    name: "buildmonitor_ui",
    platforms: [.macOS(.v12)],
    products: [
        .library(name: "buildmonitor_ui", type: .dynamic, targets: ["Bm"])
    ],
    dependencies: [
        // What every AppKit head does underneath its drawing, shared with DiffEngine's viewer, and
        // the tray's ABI, shared with DiffEngineTray. A pin of PlatformHeads, moved with the others.
        .package(url: "https://github.com/SimonCropp/PlatformHeads", exact: "0.22.0")
    ],
    targets: [
        // Exists only to import the ABI. Swift does not guarantee struct layout, so the structs
        // have to come from the C header rather than being redeclared here.
        .target(name: "CBm"),
        .target(
            name: "Bm",
            dependencies: [
                "CBm",
                .product(name: "PlatformHeadsMac", package: "PlatformHeads"),
                // The tray, platformheads_tray.h, which this library then exports beside bm.h
                // for PlatformHeads.Mac to drive.
                .product(name: "PlatformHeadsMacTray", package: "PlatformHeads")
            ],
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("ImageIO")
            ]),
        // The only head with tests of its own. Everything above a renderer is managed code and is
        // tested there; the folder panel, and what a key, a click or the wheel reports, are the few
        // things this head decides by itself, because they are AppKit's events and its panel rather
        // than anything the managed side could make and watch.
        // Turning AppKit's frames into placements is PlatformHeads', and tested there.
        .testTarget(name: "BmTests", dependencies: ["Bm", "CBm"])
    ])

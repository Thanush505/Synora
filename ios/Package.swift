// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "Synora",
    platforms: [
        .iOS(.v17)
    ],
    products: [
        .library(name: "SynoraCore", targets: ["Synora"])
    ],
    targets: [
        .target(
            name: "Synora",
            path: "Synora",
            exclude: ["Info.plist", "Synora.entitlements", "SynoraRelease.entitlements", "Assets.xcassets"]
        ),
        .testTarget(
            name: "SynoraTests",
            dependencies: ["Synora"],
            path: "SynoraTests"
        )
    ]
)

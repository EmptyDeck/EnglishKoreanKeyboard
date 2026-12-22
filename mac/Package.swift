// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "AutoHangulEnglish",
    platforms: [.macOS(.v13)],
    products: [
        .library(name: "Core", targets: ["Core"]),
        .executable(name: "CoreTests", targets: ["CoreTests"]),
        .executable(name: "AutoHangulEnglish", targets: ["App"]),
    ],
    targets: [
        .target(name: "Core"),
        .executableTarget(name: "CoreTests", dependencies: ["Core"]),
        .executableTarget(name: "App", dependencies: ["Core"]),
    ]
)

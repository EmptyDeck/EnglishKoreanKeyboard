import Foundation

/// UserDefaults only. The single piece of typed text ever stored is a word the user undid.
final class Settings {
    private let defaults = UserDefaults.standard

    init() {
        defaults.register(defaults: [
            "enabled": true,
            "excludedApps": [
                "com.1password.1password", "com.agilebits.onepassword7", "com.bitwarden.desktop",
                "org.keepassxc.keepassxc", "com.apple.keychainaccess", "com.apple.ScreenSharing",
                "com.microsoft.rdc.macos", "com.vmware.fusion", "com.parallels.desktop.console",
                "com.philandro.anydesk", "com.teamviewer.TeamViewer", "tv.parsec.www",
            ],
            "exceptions": [String](),
        ])
    }

    var enabled: Bool {
        get { defaults.bool(forKey: "enabled") }
        set { defaults.set(newValue, forKey: "enabled") }
    }

    var excludedApps: Set<String> {
        get { Set(defaults.stringArray(forKey: "excludedApps") ?? []) }
        set { defaults.set(newValue.sorted(), forKey: "excludedApps") }
    }

    var exceptions: Set<String> {
        get { Set(defaults.stringArray(forKey: "exceptions") ?? []) }
        set { defaults.set(newValue.sorted(), forKey: "exceptions") }
    }
}

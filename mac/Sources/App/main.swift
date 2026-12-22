import Cocoa
import ServiceManagement
import Core

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let settings = Settings()
    private var engine: Engine!
    private var service: KeyboardService!
    private var statusItem: NSStatusItem!
    private var permissionTimer: Timer?
    private var running = false
    private var menuApp: NSRunningApplication?
    private var selfTest: SelfTest?
    private var selfTestReport: String? {
        let arguments = CommandLine.arguments
        guard let flag = arguments.firstIndex(of: "--selftest"), flag + 1 < arguments.count else { return nil }
        return arguments[flag + 1]
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        let menu = NSMenu()
        menu.delegate = self
        statusItem.menu = menu

        do {
            let directory = Bundle.main.resourceURL!.appendingPathComponent("model")
            engine = Engine(model: try Model(directory: directory), exceptions: settings.exceptions)
        } catch {
            let alert = NSAlert()
            alert.messageText = "모델을 읽을 수 없습니다"
            alert.informativeText = "\(error)"
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        service = KeyboardService(engine: engine, settings: settings)
        service.onEnabledChanged = { [weak self] in self?.updateIcon() }
        service.onPermissionLost = { [weak self] in
            self?.running = false
            self?.waitForPermission()
        }

        // Ask once, then wait: no restart needed after the user ticks the box.
        _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
        tryStart()
        if let path = selfTestReport { startSelfTest(URL(fileURLWithPath: path)); return }
        if !running { waitForPermission() }
    }

    private func startSelfTest(_ report: URL) {
        guard running else {
            try? "ABORT: 손쉬운 사용 권한 없음\n".write(to: report, atomically: true, encoding: .utf8)
            NSApp.terminate(nil)
            return
        }
        settings.enabled = true
        // Words undone during the test must not stay in the user's list.
        let exceptions = settings.exceptions
        engine.exceptions = []
        NotificationCenter.default.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: nil) { [settings] _ in
            settings.exceptions = exceptions
        }
        selfTest = SelfTest(report: report, reset: { [service, engine] in
            service?.cancel()
            engine?.exceptions = []
        })
        selfTest?.run()
    }

    private func waitForPermission() {
        updateIcon()
        permissionTimer?.invalidate()
        permissionTimer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.tryStart() }
    }

    private func tryStart() {
        if !running && AXIsProcessTrusted() { running = service.start() }
        if running {
            permissionTimer?.invalidate()
            permissionTimer = nil
        }
        updateIcon()
    }

    private func updateIcon() {
        let image = running
            ? Bundle.main.image(forResource: settings.enabled ? "menubar" : "menubar-paused")
            : NSImage(systemSymbolName: "exclamationmark.triangle", accessibilityDescription: nil)
        image?.accessibilityDescription = "한영 자동 변환"
        image?.isTemplate = true
        statusItem.button?.image = image
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        if !running {
            add(menu, "손쉬운 사용 권한 허용하기…", #selector(openPermissions))
            menu.addItem(.separator())
        }
        let enabled = add(menu, "자동 변환 (1+2+3)", #selector(toggle))
        enabled.state = settings.enabled ? .on : .off

        menuApp = NSWorkspace.shared.frontmostApplication
        if let id = menuApp?.bundleIdentifier, id != Bundle.main.bundleIdentifier {
            let item = add(menu, "\(menuApp?.localizedName ?? id) 에서 끄기", #selector(toggleApp))
            item.state = settings.excludedApps.contains(id) ? .on : .off
        }
        let login = add(menu, "로그인할 때 실행", #selector(toggleLogin))
        login.state = SMAppService.mainApp.status == .enabled ? .on : .off

        menu.addItem(.separator())
        add(menu, "되돌린 단어 목록 비우기", #selector(forget))
        menu.addItem(withTitle: "양쪽 Shift = 직전 단어 바꾸기, 바로 ⌫ = 되돌리기", action: nil, keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "종료", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
    }

    @discardableResult
    private func add(_ menu: NSMenu, _ title: String, _ action: Selector) -> NSMenuItem {
        let item = menu.addItem(withTitle: title, action: action, keyEquivalent: "")
        item.target = self
        return item
    }

    @objc private func openPermissions() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
    }

    @objc private func toggle() {
        service.setEnabled(!settings.enabled)
    }

    @objc private func toggleApp() {
        guard let id = menuApp?.bundleIdentifier else { return }
        var apps = settings.excludedApps
        if apps.remove(id) == nil { apps.insert(id) }
        settings.excludedApps = apps
    }

    @objc private func toggleLogin() {
        do {
            if SMAppService.mainApp.status == .enabled {
                try SMAppService.mainApp.unregister()
            } else {
                try SMAppService.mainApp.register()
            }
        } catch {
            NSLog("login item: \(error)")
        }
    }

    @objc private func forget() {
        engine.exceptions = []
        settings.exceptions = []
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()

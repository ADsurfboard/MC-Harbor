import AppKit
import SwiftUI

@main
enum HarborLightApplication {
    @MainActor static func main() {
        let app = NSApplication.shared
        let delegate = LightAppDelegate()
        app.setActivationPolicy(.regular)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}

@MainActor
private final class LightAppDelegate: NSObject, NSApplicationDelegate {
    private let model = LauncherModel()
    private var window: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        installMenus()
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1080, height: 730),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = HarborBrand.name
        window.contentMinSize = NSSize(width: 900, height: 620)
        window.contentView = NSHostingView(rootView: LauncherRoot(model: model))
        window.isReleasedWhenClosed = false
        window.center()
        window.setFrameAutosaveName("MC Harbor Light")
        self.window = window
        HarborWindowController.shared.register(window)
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        HarborWindowController.shared.showMainWindow()
        return true
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls {
            if url.isFileURL { model.importPack(url) }
            else { model.openInstanceShortcut(url) }
        }
    }

    private func installMenus() {
        let bar = NSMenu()
        let appItem = NSMenuItem()
        let appMenu = NSMenu(title: HarborBrand.name)
        appMenu.addItem(command("关于 " + HarborBrand.name, action: #selector(about)))
        appMenu.addItem(command("设置…", action: #selector(settings), key: ","))
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "退出 " + HarborBrand.name, action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        bar.addItem(appItem)
        let fileItem = NSMenuItem()
        let file = NSMenu(title: "文件")
        file.addItem(command("刷新游戏库", action: #selector(refresh), key: "r"))
        file.addItem(command("导入整合包…", action: #selector(importPack), key: "i"))
        file.addItem(command("播放欢迎播报", action: #selector(welcome)))
        fileItem.submenu = file
        bar.addItem(fileItem)
        let editItem = NSMenuItem()
        let edit = NSMenu(title: "编辑")
        for (name, selector, key) in [("撤销", "undo:", "z"), ("剪切", "cut:", "x"), ("复制", "copy:", "c"),
                                     ("粘贴", "paste:", "v"), ("全选", "selectAll:", "a")] {
            edit.addItem(withTitle: name, action: NSSelectorFromString(selector), keyEquivalent: key)
        }
        editItem.submenu = edit
        bar.addItem(editItem)
        let windowItem = NSMenuItem()
        let windows = NSMenu(title: "窗口")
        windows.addItem(command("显示启动器", action: #selector(showWindow), key: "1"))
        windows.addItem(withTitle: "最小化", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windows.addItem(withTitle: "关闭窗口", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        windowItem.submenu = windows
        bar.addItem(windowItem)
        NSApp.mainMenu = bar
        NSApp.windowsMenu = windows
    }

    private func command(_ title: String, action: Selector, key: String = "") -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
        item.target = self
        return item
    }

    @objc private func about() { NSApp.orderFrontStandardAboutPanel(nil) }
    @objc private func settings() {
        model.inspectedGame = nil
        model.modal = nil
        model.section = .settings
        showWindow()
    }
    @objc private func refresh() { model.scan() }
    @objc private func importPack() { model.importPack() }
    @objc private func welcome() { model.showIntro = true; showWindow() }
    @objc private func showWindow() { HarborWindowController.shared.showMainWindow() }
}

import AppKit
import ApplicationServices
import Combine
import Foundation
import SwiftUI

// MARK: - Key Codes & Device Masks

enum MacKeyCode {
    static let ansiC: CGKeyCode = 8
    static let ansiX: CGKeyCode = 7
    static let ansiV: CGKeyCode = 9
    static let rightCommand: CGKeyCode = 54
    static let rightOption: CGKeyCode = 61
    static let rightControl: CGKeyCode = 62

    // Device-dependent modifier bitmasks (from IOLLEvent.h)
    static let rightCmdMask: UInt64 = 0x00000010
    static let rightOptMask: UInt64 = 0x00000040
    static let rightCtrlMask: UInt64 = 0x00002000
}

enum MiddleKeyTarget: String, CaseIterable, Identifiable {
    case rightOption = "RightOption"
    case rightControl = "RightControl"
    case rightCommand = "RightCommand"

    var id: String { rawValue }

    var label: String {
        switch self {
        case .rightOption: return "右 Option (⌥)"
        case .rightControl: return "右 Control (⌃)"
        case .rightCommand: return "右 Command (⌘)"
        }
    }

    var keyCode: CGKeyCode {
        switch self {
        case .rightOption: return MacKeyCode.rightOption
        case .rightControl: return MacKeyCode.rightControl
        case .rightCommand: return MacKeyCode.rightCommand
        }
    }

    var modifierFlags: CGEventFlags {
        switch self {
        case .rightOption:
            return CGEventFlags(rawValue: CGEventFlags.maskAlternate.rawValue | MacKeyCode.rightOptMask)
        case .rightControl:
            return CGEventFlags(rawValue: CGEventFlags.maskControl.rawValue | MacKeyCode.rightCtrlMask)
        case .rightCommand:
            return CGEventFlags(rawValue: CGEventFlags.maskCommand.rawValue | MacKeyCode.rightCmdMask)
        }
    }
}

enum PasteShortcutMode: String, CaseIterable, Identifiable {
    case cmdV = "CmdV"
    case ctrlV = "CtrlV"

    var id: String { rawValue }

    var label: String {
        switch self {
        case .cmdV: return "Cmd + V（推荐）"
        case .ctrlV: return "Ctrl + V（未开键位映射）"
        }
    }
}

// MARK: - Persistent Config

final class AppSettings {
    private let defaults = UserDefaults.standard

    var delayMs: Int {
        get {
            let v = defaults.integer(forKey: "DelayMs")
            return [150, 250, 400, 600].contains(v) ? v : 250
        }
        set { defaults.set(newValue, forKey: "DelayMs") }
    }

    var pasteShortcut: PasteShortcutMode {
        get {
            if let raw = defaults.string(forKey: "PasteShortcut"),
               let mode = PasteShortcutMode(rawValue: raw) {
                return mode
            }
            return .cmdV
        }
        set { defaults.set(newValue.rawValue, forKey: "PasteShortcut") }
    }

    var middleKeyEnabled: Bool {
        get {
            if defaults.object(forKey: "MiddleKeyEnabled") == nil { return true }
            return defaults.bool(forKey: "MiddleKeyEnabled")
        }
        set { defaults.set(newValue, forKey: "MiddleKeyEnabled") }
    }

    var middleKeyTarget: MiddleKeyTarget {
        get {
            if let raw = defaults.string(forKey: "MiddleKeyTarget"),
               let t = MiddleKeyTarget(rawValue: raw) {
                return t
            }
            return .rightOption
        }
        set { defaults.set(newValue.rawValue, forKey: "MiddleKeyTarget") }
    }

    var disableInGame: Bool {
        get {
            if defaults.object(forKey: "DisableInGame") == nil { return true }
            return defaults.bool(forKey: "DisableInGame")
        }
        set { defaults.set(newValue, forKey: "DisableInGame") }
    }

    var customGames: String {
        get { defaults.string(forKey: "CustomGames") ?? "" }
        set { defaults.set(newValue, forKey: "CustomGames") }
    }
}

// MARK: - macOS Game Detector

struct MacGameDetector {
    private static let nonGameBundlePrefixes: [String] = [
        "com.apple.",
        "com.netease.uu",
        "com.netease.gameviewer",
        "com.uuautopaste.",
        "com.google.Chrome",
        "com.microsoft.edgemac",
        "org.mozilla.firefox",
        "company.thebrowser.Browser",
        "com.tencent.xinWeChat",
        "com.tencent.WeWorkMac",
        "com.tencent.qq",
        "com.tencent.inputmethod.wetype",
        "com.bytedance.doubao",
        "ru.keepcoder.Telegram",
        "com.hnc.Discord",
        "com.microsoft.VSCode",
        "com.googlecode.iterm2",
        "com.valvesoftware.steam",
        "com.epicgames.EpicGamesLauncher"
    ]

    private static let nonGameNames: Set<String> = [
        "finder", "safari", "google chrome", "microsoft edge", "firefox", "arc",
        "wechat", "微信", "企业微信", "qq", "telegram", "discord", "slack",
        "uu远程", "网易uu远程", "gameviewer", "uuautopaste", "uu远程语音助手",
        "code", "visual studio code", "xcode", "terminal", "iterm2", "notes",
        "steam", "epic games launcher", "battle.net"
    ]

    private static let gamePathMarkers: [String] = [
        "/steamapps/common/",
        "/epic games/",
        "/riot games/",
        "/battle.net/",
        "/crossover/",
        "/whisky/",
        "/heroic/",
        "/applications/games/"
    ]

    static func isUURemoteApp(_ app: NSRunningApplication?) -> Bool {
        guard let app = app else { return false }
        let bid = (app.bundleIdentifier ?? "").lowercased()
        let name = (app.localizedName ?? "").lowercased()
        return bid.contains("gameviewer") ||
               bid.contains("netease.uu") ||
               name.contains("gameviewer") ||
               name.contains("uu远程")
    }

    static func isGameApp(_ app: NSRunningApplication?, customGames: Set<String>) -> (Bool, String, String) {
        guard let app = app else { return (false, "", "") }
        let name = app.localizedName ?? app.executableURL?.deletingPathExtension().lastPathComponent ?? ""
        let lowerName = name.lowercased()
        let bid = (app.bundleIdentifier ?? "").lowercased()

        // 1. Custom game list takes top priority
        if customGames.contains(lowerName) || (!bid.isEmpty && customGames.contains(bid)) {
            return (true, name, "自定义游戏列表")
        }

        // 2. Non-game whitelist
        if nonGameNames.contains(lowerName) {
            return (false, name, "")
        }
        for prefix in nonGameBundlePrefixes {
            if bid.hasPrefix(prefix.lowercased()) {
                return (false, name, "")
            }
        }

        // 3. Bundle path markers (Steam, Epic, CrossOver, etc.)
        let bundlePath = (app.bundleURL?.path ?? app.executableURL?.path ?? "").lowercased()
        for marker in gamePathMarkers {
            if bundlePath.contains(marker) {
                return (true, name, "游戏平台目录")
            }
        }

        // 4. Info.plist App Store game category or Unity/Unreal engine resources
        if let bundleURL = app.bundleURL, let bundle = Bundle(url: bundleURL) {
            if let category = bundle.object(forInfoDictionaryKey: "LSApplicationCategoryType") as? String,
               category.lowercased().contains("games") {
                return (true, name, "macOS 游戏类别")
            }
            let fm = FileManager.default
            let unityLib = bundleURL.appendingPathComponent("Contents/Frameworks/UnityPlayer.dylib").path
            let unityData = bundleURL.appendingPathComponent("Contents/Resources/Data/boot.config").path
            if fm.fileExists(atPath: unityLib) || fm.fileExists(atPath: unityData) {
                return (true, name, "Unity 引擎游戏")
            }
        }

        return (false, name, "")
    }
}

// MARK: - LaunchAgent Autostart Helper

enum LaunchAgentManager {
    private static let label = "com.uuautopaste.mac"

    private static var plistURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/LaunchAgents/\(label).plist")
    }

    static var isEnabled: Bool {
        FileManager.default.fileExists(atPath: plistURL.path)
    }

    static func setEnabled(_ enable: Bool) throws {
        let fm = FileManager.default
        if !enable {
            if fm.fileExists(atPath: plistURL.path) {
                try fm.removeItem(at: plistURL)
            }
            return
        }

        let dir = plistURL.deletingLastPathComponent()
        if !fm.fileExists(atPath: dir.path) {
            try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        }

        let execPath = Bundle.main.executablePath ?? ProcessInfo.processInfo.arguments[0]
        let dict: [String: Any] = [
            "Label": label,
            "ProgramArguments": [execPath, "--minimized"],
            "RunAtLoad": true,
            "KeepAlive": false
        ]
        let data = try PropertyListSerialization.data(fromPropertyList: dict, format: .xml, options: 0)
        try data.write(to: plistURL)
    }
}

// MARK: - Core Controller

struct LogEntry: Identifiable {
    let id = UUID()
    let text: String
    let kind: Kind

    enum Kind {
        case normal, success, warning, muted, error
    }
}

final class AppController: ObservableObject {
    static let version = "v1.3.4"

    private let settings = AppSettings()

    @Published var pasteEnabled: Bool = true
    @Published var delayMs: Int = 250
    @Published var pasteShortcut: PasteShortcutMode = .cmdV
    @Published var pasteCount: Int = 0

    @Published var middleKeyEnabled: Bool = true
    @Published var middleKeyTarget: MiddleKeyTarget = .rightOption
    @Published var disableInGame: Bool = true
    @Published var customGamesRaw: String = ""

    @Published var foregroundIsGame: Bool = false
    @Published var foregroundGameName: String = ""
    @Published var autoStartEnabled: Bool = false
    @Published var accessibilityTrusted: Bool = false
    @Published var logs: [LogEntry] = []

    var onStatusChange: (() -> Void)?

    private var customGameSet: Set<String> = []
    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?

    private var middleRemappedDown: Bool = false
    private var activeRemappedTarget: MiddleKeyTarget = .rightOption

    private var lastCopyCutTime: TimeInterval = 0
    private var lastPasteChangeCount: Int = NSPasteboard.general.changeCount
    private var lastPastedText: String?
    private var lastPastedTime: TimeInterval = 0
    private var clipboardTimer: Timer?
    private var permissionTimer: Timer?
    private var pendingPasteWorkItem: DispatchWorkItem?

    init() {
        delayMs = settings.delayMs
        pasteShortcut = settings.pasteShortcut
        middleKeyEnabled = settings.middleKeyEnabled
        middleKeyTarget = settings.middleKeyTarget
        disableInGame = settings.disableInGame
        customGamesRaw = settings.customGames
        customGameSet = Self.parseCustomGames(customGamesRaw)
        autoStartEnabled = LaunchAgentManager.isEnabled
        accessibilityTrusted = AXIsProcessTrusted()

        setupWorkspaceObserver()
        evaluateFrontmostApp(logChange: false)
        startClipboardPolling()
        installEventTap()
        startPermissionWatcher()

        log("启动成功 (\(Self.version)) · 粘贴延迟 \(delayMs)ms · 中键映射=\(middleKeyEnabled ? middleKeyTarget.label : "关")", kind: .normal)
        if !accessibilityTrusted {
            log("[权限提示] 尚未授予「辅助功能」权限，自动粘贴与中键映射需要授权后生效", kind: .warning)
        }
    }

    deinit {
        stopAll()
    }

    func stopAll() {
        releaseRemappedKeyIfDown()
        clipboardTimer?.invalidate()
        permissionTimer?.invalidate()
        pendingPasteWorkItem?.cancel()
        if let tap = eventTap {
            CGEvent.tapEnable(tap: tap, enable: false)
        }
        if let src = runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), src, .commonModes)
        }
        eventTap = nil
        runLoopSource = nil
    }

    // MARK: - Settings Mutators

    func setPasteEnabled(_ value: Bool) {
        pasteEnabled = value
        log(value ? "已开启 UU远程自动粘贴" : "已暂停 UU远程自动粘贴", kind: .normal)
        onStatusChange?()
    }

    func setDelay(_ ms: Int) {
        delayMs = ms
        settings.delayMs = ms
        log("剪贴板同步延迟已调整为 \(ms)ms", kind: .normal)
    }

    func setPasteShortcut(_ mode: PasteShortcutMode) {
        pasteShortcut = mode
        settings.pasteShortcut = mode
        log("自动粘贴快捷键已切换为 \(mode.label)", kind: .normal)
    }

    func setMiddleKeyEnabled(_ value: Bool) {
        if !value { releaseRemappedKeyIfDown() }
        middleKeyEnabled = value
        settings.middleKeyEnabled = value
        log(value ? "已开启鼠标中键映射 (\(middleKeyTarget.label))" : "已关闭鼠标中键映射", kind: .normal)
        onStatusChange?()
    }

    func setMiddleKeyTarget(_ target: MiddleKeyTarget) {
        releaseRemappedKeyIfDown()
        middleKeyTarget = target
        settings.middleKeyTarget = target
        log("鼠标中键映射目标已切换为 \(target.label)", kind: .normal)
    }

    func setDisableInGame(_ value: Bool) {
        disableInGame = value
        settings.disableInGame = value
        log("游戏前台自动避让已\(value ? "开启" : "关闭")", kind: .normal)
    }

    func setCustomGames(_ raw: String) {
        customGamesRaw = raw
        settings.customGames = raw
        customGameSet = Self.parseCustomGames(raw)
        evaluateFrontmostApp(logChange: true)
        log("已更新自定义游戏名单 (\(customGameSet.count) 项)", kind: .normal)
    }

    func setAutoStart(_ enable: Bool) {
        do {
            try LaunchAgentManager.setEnabled(enable)
            autoStartEnabled = LaunchAgentManager.isEnabled
            log(autoStartEnabled ? "已开启开机自启动（后台静默启动）" : "已取消开机自启动", kind: .normal)
        } catch {
            log("设置开机自启动失败: \(error.localizedDescription)", kind: .error)
        }
    }

    func requestAccessibilityPermission() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        let options = [key: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    func clearLogs() {
        logs.removeAll()
    }

    func allLogsText() -> String {
        logs.map { $0.text }.joined(separator: "\n")
    }

    private static func parseCustomGames(_ raw: String) -> Set<String> {
        let separators = CharacterSet(charactersIn: ",;，；\n\r")
        var result = Set<String>()
        for part in raw.components(separatedBy: separators) {
            let trimmed = part.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if !trimmed.isEmpty {
                result.insert(trimmed.replacingOccurrences(of: ".app", with: ""))
            }
        }
        return result
    }

    // MARK: - Frontmost App & Game Detection

    private func setupWorkspaceObserver() {
        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            self?.evaluateFrontmostApp(logChange: true)
        }
    }

    private func evaluateFrontmostApp(logChange: Bool) {
        let front = NSWorkspace.shared.frontmostApplication
        let (isGame, appName, reason) = MacGameDetector.isGameApp(front, customGames: customGameSet)
        let changed = (isGame != foregroundIsGame) || (isGame && appName != foregroundGameName)

        foregroundIsGame = isGame
        foregroundGameName = isGame ? appName : ""

        if changed && logChange && middleKeyEnabled && disableInGame {
            if isGame {
                releaseRemappedKeyIfDown()
                log("[游戏避让] 切入游戏 (\(appName) · \(reason))，鼠标中键映射已临时禁用", kind: .warning)
            } else {
                log("[游戏避让] 切回桌面/应用 (\(appName.isEmpty ? "桌面" : appName))，鼠标中键映射已恢复", kind: .warning)
            }
        }
    }

    // MARK: - Permission Watcher

    private func startPermissionWatcher() {
        permissionTimer = Timer.scheduledTimer(withTimeInterval: 2.0, repeats: true) { [weak self] _ in
            guard let self = self else { return }
            let trusted = AXIsProcessTrusted()
            if trusted != self.accessibilityTrusted {
                self.accessibilityTrusted = trusted
                if trusted {
                    self.log("[权限已授予] 辅助功能权限已生效，正在启用全局监听", kind: .success)
                    self.installEventTap()
                }
            } else if trusted && self.eventTap == nil {
                self.installEventTap()
            }
        }
    }

    // MARK: - CGEventTap (Mouse Middle Remap + Copy/Cut Guard)

    private func installEventTap() {
        guard eventTap == nil, AXIsProcessTrusted() else { return }

        let mask: CGEventMask =
            (1 << CGEventType.otherMouseDown.rawValue) |
            (1 << CGEventType.otherMouseUp.rawValue) |
            (1 << CGEventType.keyDown.rawValue)

        let refcon = Unmanaged.passUnretained(self).toOpaque()
        let callback: CGEventTapCallBack = { _, type, event, refcon in
            guard let refcon = refcon else { return Unmanaged.passUnretained(event) }
            let ctrl = Unmanaged<AppController>.fromOpaque(refcon).takeUnretainedValue()
            return ctrl.handleEventTap(type: type, event: event)
        }

        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: callback,
            userInfo: refcon
        ) else {
            log("[监听失败] 无法创建 CGEventTap，请检查系统「辅助功能」权限", kind: .error)
            return
        }

        eventTap = tap
        let src = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        runLoopSource = src
        CFRunLoopAddSource(CFRunLoopGetMain(), src, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    private func handleEventTap(type: CGEventType, event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap = eventTap {
                CGEvent.tapEnable(tap: tap, enable: true)
            }
            return Unmanaged.passUnretained(event)
        }

        if type == .keyDown {
            let keyCode = CGKeyCode(event.getIntegerValueField(.keyboardEventKeycode))
            if keyCode == MacKeyCode.ansiC || keyCode == MacKeyCode.ansiX {
                let flags = event.flags
                if flags.contains(.maskCommand) || flags.contains(.maskControl) {
                    lastCopyCutTime = Date().timeIntervalSince1970
                }
            }
            return Unmanaged.passUnretained(event)
        }

        let buttonNumber = event.getIntegerValueField(.mouseEventButtonNumber)
        if buttonNumber != 2 {
            return Unmanaged.passUnretained(event)
        }

        if type == .otherMouseDown {
            if middleKeyEnabled && !(disableInGame && foregroundIsGame) {
                activeRemappedTarget = middleKeyTarget
                middleRemappedDown = true
                postModifierKey(target: activeRemappedTarget, pressed: true)
                return nil // swallow middle click down
            }
        } else if type == .otherMouseUp {
            if middleRemappedDown {
                middleRemappedDown = false
                postModifierKey(target: activeRemappedTarget, pressed: false)
                return nil // swallow middle click up
            }
        }

        return Unmanaged.passUnretained(event)
    }

    private func releaseRemappedKeyIfDown() {
        if middleRemappedDown {
            middleRemappedDown = false
            postModifierKey(target: activeRemappedTarget, pressed: false)
        }
    }

    private func postModifierKey(target: MiddleKeyTarget, pressed: Bool) {
        guard let ev = CGEvent(keyboardEventSource: nil, virtualKey: target.keyCode, keyDown: pressed) else { return }
        ev.type = .flagsChanged
        ev.flags = pressed ? target.modifierFlags : []
        ev.post(tap: .cghidEventTap)
    }

    // MARK: - Clipboard Auto-Paste

    private func startClipboardPolling() {
        clipboardTimer = Timer.scheduledTimer(withTimeInterval: 0.1, repeats: true) { [weak self] _ in
            self?.checkClipboard()
        }
    }

    private func checkClipboard() {
        let pb = NSPasteboard.general
        let currentCount = pb.changeCount
        guard currentCount != lastPasteChangeCount else { return }
        lastPasteChangeCount = currentCount

        guard pasteEnabled else { return }

        let front = NSWorkspace.shared.frontmostApplication
        guard MacGameDetector.isUURemoteApp(front) else { return }

        let now = Date().timeIntervalSince1970
        if now - lastCopyCutTime < 1.5 {
            log("[跳过] 刚刚按下复制/剪切快捷键", kind: .muted)
            return
        }

        guard let text = pb.string(forType: .string), !text.isEmpty else { return }

        if lastPastedText == text && (now - lastPastedTime) < 1.5 {
            log("[跳过] 1.5 秒内重复内容", kind: .muted)
            return
        }

        let preview = text.replacingOccurrences(of: "\n", with: " ")
        let shortPreview = preview.count > 20 ? String(preview.prefix(20)) + "..." : preview
        log("[检测到文本] \(delayMs)ms 后粘贴 · \"\(shortPreview)\"", kind: .normal)

        pendingPasteWorkItem?.cancel()
        let work = DispatchWorkItem { [weak self] in
            self?.performAutoPaste(expectedText: text)
        }
        pendingPasteWorkItem = work
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(delayMs), execute: work)
    }

    private func performAutoPaste(expectedText: String) {
        guard pasteEnabled else { return }
        let front = NSWorkspace.shared.frontmostApplication
        guard MacGameDetector.isUURemoteApp(front) else {
            log("[取消粘贴] 当前前台已切出 UU远程", kind: .muted)
            return
        }

        guard AXIsProcessTrusted() else {
            log("[粘贴失败] 缺少辅助功能权限，无法模拟按键", kind: .error)
            return
        }

        let modFlag: CGEventFlags = (pasteShortcut == .cmdV) ? .maskCommand : .maskControl
        guard let down = CGEvent(keyboardEventSource: nil, virtualKey: MacKeyCode.ansiV, keyDown: true),
              let up = CGEvent(keyboardEventSource: nil, virtualKey: MacKeyCode.ansiV, keyDown: false) else {
            return
        }
        down.flags = modFlag
        up.flags = modFlag
        down.post(tap: .cghidEventTap)
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(25)) {
            up.post(tap: .cghidEventTap)
        }

        lastPastedText = expectedText
        lastPastedTime = Date().timeIntervalSince1970
        pasteCount += 1
        let keyLabel = pasteShortcut == .cmdV ? "Cmd+V" : "Ctrl+V"
        log("[已自动粘贴] \(keyLabel) 成功 · 长度=\(expectedText.count)", kind: .success)
    }

    // MARK: - Logging

    func log(_ message: String, kind: LogEntry.Kind) {
        let df = DateFormatter()
        df.dateFormat = "HH:mm:ss"
        let line = "[\(df.string(from: Date()))] \(message)"
        DispatchQueue.main.async {
            self.logs.append(LogEntry(text: line, kind: kind))
            if self.logs.count > 200 {
                self.logs.removeFirst(self.logs.count - 200)
            }
        }
    }
}

// MARK: - SwiftUI Interface

struct MainView: View {
    @ObservedObject var app: AppController
    let onHide: () -> Void
    let onExit: () -> Void

    @State private var showCustomGamesSheet = false
    @State private var draftCustomGames = ""

    private let bgCanvas = Color(red: 244 / 255, green: 246 / 255, blue: 250 / 255)
    private let cardBorder = Color(red: 228 / 255, green: 233 / 255, blue: 242 / 255)
    private let accent = Color(red: 16 / 255, green: 163 / 255, blue: 127 / 255)
    private let amber = Color(red: 217 / 255, green: 119 / 255, blue: 6 / 255)
    private let textPrimary = Color(red: 24 / 255, green: 32 / 255, blue: 48 / 255)
    private let textSecondary = Color(red: 104 / 255, green: 116 / 255, blue: 138 / 255)

    var body: some View {
        VStack(spacing: 12) {
            // Header
            HStack(spacing: 12) {
                ZStack {
                    Circle()
                        .fill(
                            LinearGradient(
                                colors: (app.pasteEnabled || app.middleKeyEnabled)
                                    ? [Color(red: 20 / 255, green: 184 / 255, blue: 144 / 255), Color(red: 13 / 255, green: 148 / 255, blue: 115 / 255)]
                                    : [Color.gray.opacity(0.65), Color.gray.opacity(0.85)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: 42, height: 42)
                    Text("UU")
                        .font(.system(size: 14, weight: .bold))
                        .foregroundColor(.white)
                }

                VStack(alignment: .leading, spacing: 3) {
                    HStack(spacing: 8) {
                        Text("UU远程语音助手")
                            .font(.system(size: 16, weight: .bold))
                            .foregroundColor(textPrimary)
                        Text("\(AppController.version) · macOS")
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundColor(accent)
                            .padding(.horizontal, 8)
                            .padding(.vertical, 2)
                            .background(Color(red: 234 / 255, green: 246 / 255, blue: 242 / 255))
                            .clipShape(Capsule())
                    }
                    Text((app.pasteEnabled || app.middleKeyEnabled)
                         ? "运行中 · 本次会话已自动粘贴 \(app.pasteCount) 次 · 单击状态栏图标可随时唤出"
                         : "功能已全部暂停 · 打开下方开关即可恢复")
                        .font(.system(size: 11.5))
                        .foregroundColor((app.pasteEnabled || app.middleKeyEnabled) ? accent : textSecondary)
                }
                Spacer()
            }

            // Accessibility Permission Banner
            if !app.accessibilityTrusted {
                HStack(spacing: 10) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .foregroundColor(amber)
                    Text("请先在「系统设置 → 隐私与安全性 → 辅助功能」中勾选本应用，以启用自动粘贴与中键映射。")
                        .font(.system(size: 11.5))
                        .foregroundColor(textPrimary)
                    Spacer()
                    Button("前往授权") {
                        app.requestAccessibilityPermission()
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(amber)
                    .controlSize(.small)
                }
                .padding(10)
                .background(Color(red: 255 / 255, green: 251 / 255, blue: 235 / 255))
                .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color(red: 253 / 255, green: 230 / 255, blue: 138 / 255), lineWidth: 1))
                .cornerRadius(12)
            }

            // Card 1: UU远程自动粘贴
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("UU远程自动粘贴")
                            .font(.system(size: 13.5, weight: .bold))
                            .foregroundColor(textPrimary)
                        Text("在 UU远程窗口内语音输入后，延迟同步并自动发送粘贴快捷键")
                            .font(.system(size: 11))
                            .foregroundColor(textSecondary)
                    }
                    Spacer()
                    Toggle("", isOn: Binding(get: { app.pasteEnabled }, set: { app.setPasteEnabled($0) }))
                        .toggleStyle(.switch)
                        .tint(accent)
                        .labelsHidden()
                }

                // Delay segmented bar
                HStack(spacing: 4) {
                    ForEach([150, 250, 400, 600], id: \.self) { ms in
                        Button(action: { app.setDelay(ms) }) {
                            Text("\(ms) ms")
                                .font(.system(size: 12, weight: app.delayMs == ms ? .semibold : .regular))
                                .foregroundColor(app.delayMs == ms ? .white : textPrimary)
                                .frame(maxWidth: .infinity)
                                .padding(.vertical, 6)
                                .background(app.delayMs == ms ? accent : Color.clear)
                                .cornerRadius(7)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(3)
                .background(Color(red: 241 / 255, green: 244 / 255, blue: 249 / 255))
                .cornerRadius(9)

                HStack {
                    Text("粘贴快捷键")
                        .font(.system(size: 12))
                        .foregroundColor(textPrimary)
                    Spacer()
                    Picker("", selection: Binding(get: { app.pasteShortcut }, set: { app.setPasteShortcut($0) })) {
                        ForEach(PasteShortcutMode.allCases) { mode in
                            Text(mode.label).tag(mode)
                        }
                    }
                    .pickerStyle(.segmented)
                    .frame(width: 260)
                }
            }
            .padding(14)
            .background(Color.white)
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(cardBorder, lineWidth: 1))
            .cornerRadius(14)

            // Card 2: 鼠标中键映射（游戏自动避让）
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("鼠标中键按压映射语音键")
                            .font(.system(size: 13.5, weight: .bold))
                            .foregroundColor(textPrimary)
                        Text("按住鼠标中键模拟右侧修饰键，全局适用（网页 / 微信 / UU远程）")
                            .font(.system(size: 11))
                            .foregroundColor(textSecondary)
                    }
                    Spacer()
                    Toggle("", isOn: Binding(get: { app.middleKeyEnabled }, set: { app.setMiddleKeyEnabled($0) }))
                        .toggleStyle(.switch)
                        .tint(accent)
                        .labelsHidden()
                }

                HStack(spacing: 4) {
                    ForEach(MiddleKeyTarget.allCases) { target in
                        Button(action: { app.setMiddleKeyTarget(target) }) {
                            Text(target.label)
                                .font(.system(size: 12, weight: app.middleKeyTarget == target ? .semibold : .regular))
                                .foregroundColor(app.middleKeyTarget == target ? .white : textPrimary)
                                .frame(maxWidth: .infinity)
                                .padding(.vertical, 6)
                                .background(app.middleKeyTarget == target ? accent : Color.clear)
                                .cornerRadius(7)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(3)
                .background(Color(red: 241 / 255, green: 244 / 255, blue: 249 / 255))
                .cornerRadius(9)

                Divider()

                HStack {
                    Text("游戏前台自动禁用（切到桌面 / 网页 / 微信自动恢复）")
                        .font(.system(size: 12))
                        .foregroundColor(textPrimary)
                    Spacer()
                    Toggle("", isOn: Binding(get: { app.disableInGame }, set: { app.setDisableInGame($0) }))
                        .toggleStyle(.switch)
                        .tint(accent)
                        .labelsHidden()
                }

                HStack {
                    Text(gameStatusText)
                        .font(.system(size: 11.5))
                        .foregroundColor(gameStatusColor)
                    Spacer()
                    Button("自定义游戏名单") {
                        draftCustomGames = app.customGamesRaw
                        showCustomGamesSheet = true
                    }
                    .controlSize(.small)
                }
            }
            .padding(14)
            .background(Color.white)
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(cardBorder, lineWidth: 1))
            .cornerRadius(14)

            // Card 3: 实时运行日志
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("实时运行日志")
                        .font(.system(size: 13, weight: .bold))
                        .foregroundColor(textPrimary)
                    Spacer()
                    Button("复制") {
                        let pb = NSPasteboard.general
                        pb.clearContents()
                        pb.setString(app.allLogsText(), forType: .string)
                    }
                    .controlSize(.small)
                    Button("清空") {
                        app.clearLogs()
                    }
                    .controlSize(.small)
                }

                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 3) {
                            ForEach(app.logs) { entry in
                                Text(entry.text)
                                    .font(.system(size: 11.5, design: .monospaced))
                                    .foregroundColor(colorForLog(entry.kind))
                                    .textSelection(.enabled)
                                    .id(entry.id)
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(8)
                    }
                    .frame(height: 120)
                    .background(Color(red: 248 / 255, green: 250 / 255, blue: 252 / 255))
                    .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color(red: 234 / 255, green: 238 / 255, blue: 245 / 255), lineWidth: 1))
                    .cornerRadius(10)
                    .onChange(of: app.logs.count) { _ in
                        if let last = app.logs.last {
                            proxy.scrollTo(last.id, anchor: .bottom)
                        }
                    }
                }
            }
            .padding(14)
            .background(Color.white)
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(cardBorder, lineWidth: 1))
            .cornerRadius(14)

            // Footer
            HStack {
                Toggle("开机自启动", isOn: Binding(get: { app.autoStartEnabled }, set: { app.setAutoStart($0) }))
                    .toggleStyle(.switch)
                    .tint(accent)
                    .font(.system(size: 12))
                    .foregroundColor(textSecondary)
                Spacer()
                Button("收起至状态栏", action: onHide)
                    .controlSize(.regular)
                Button("完全退出", action: onExit)
                    .controlSize(.regular)
                    .foregroundColor(.red)
            }
            .padding(.top, 2)
        }
        .padding(16)
        .frame(width: 556)
        .background(bgCanvas)
        .sheet(isPresented: $showCustomGamesSheet) {
            VStack(alignment: .leading, spacing: 12) {
                Text("自定义游戏名单")
                    .font(.headline)
                Text("Steam / Epic / App Store 游戏分类 / Unity 游戏已自动识别。若某个游戏未被识别，可填写应用名称或 Bundle ID（逗号分隔）：")
                    .font(.system(size: 12))
                    .foregroundColor(.secondary)
                TextEditor(text: $draftCustomGames)
                    .font(.system(size: 12.5))
                    .frame(height: 90)
                    .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.gray.opacity(0.3)))
                HStack {
                    Spacer()
                    Button("取消") { showCustomGamesSheet = false }
                    Button("保存") {
                        app.setCustomGames(draftCustomGames)
                        showCustomGamesSheet = false
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(accent)
                }
            }
            .padding(18)
            .frame(width: 420)
        }
    }

    private var gameStatusText: String {
        if !app.middleKeyEnabled {
            return "当前状态：鼠标中键映射已关闭"
        }
        if app.disableInGame && app.foregroundIsGame {
            return "当前状态：游戏中 (\(app.foregroundGameName)) · 已临时禁用"
        }
        return "当前状态：生效中（按住中键 = \(app.middleKeyTarget.label)）"
    }

    private var gameStatusColor: Color {
        if !app.middleKeyEnabled { return textSecondary }
        if app.disableInGame && app.foregroundIsGame { return amber }
        return accent
    }

    private func colorForLog(_ kind: LogEntry.Kind) -> Color {
        switch kind {
        case .success: return accent
        case .warning: return amber
        case .error: return .red
        case .muted: return Color.gray
        case .normal: return Color(red: 51 / 255, green: 65 / 255, blue: 85 / 255)
        }
    }
}

// MARK: - AppDelegate & Status Bar

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var statusItem: NSStatusItem!
    private var controller: AppController!
    private var mainWindow: NSWindow!
    private var startMinimized: Bool = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        startMinimized = CommandLine.arguments.contains("--minimized")
        controller = AppController()
        controller.onStatusChange = { [weak self] in
            self?.refreshStatusIcon()
        }

        setupStatusItem()
        setupMainWindow()

        if !startMinimized {
            showMainWindow()
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showMainWindow()
        return true
    }

    private func setupStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        refreshStatusIcon()
        if let btn = statusItem.button {
            btn.action = #selector(onStatusBarClick(_:))
            btn.target = self
            btn.sendAction(on: [.leftMouseUp, .rightMouseUp])
        }
    }

    private func refreshStatusIcon() {
        let active = controller.pasteEnabled || controller.middleKeyEnabled
        statusItem.button?.image = makeMenuBarIcon(active: active)
        statusItem.button?.toolTip = active ? "UU远程语音助手：运行中（左键打开界面）" : "UU远程语音助手：已暂停"
    }

    private func makeMenuBarIcon(active: Bool) -> NSImage {
        let size = NSSize(width: 18, height: 18)
        let img = NSImage(size: size)
        img.lockFocus()
        let rect = NSRect(x: 0.5, y: 0.5, width: 17, height: 17)
        let color = active
            ? NSColor(calibratedRed: 16 / 255, green: 163 / 255, blue: 127 / 255, alpha: 1)
            : NSColor.systemGray
        color.setFill()
        NSBezierPath(ovalIn: rect).fill()

        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 8.5, weight: .bold),
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: "UU", attributes: attrs)
        let sSize = str.size()
        str.draw(at: NSPoint(x: (18 - sSize.width) / 2, y: (18 - sSize.height) / 2))
        img.unlockFocus()
        img.isTemplate = false
        return img
    }

    @objc private func onStatusBarClick(_ sender: NSStatusBarButton) {
        if let event = NSApp.currentEvent, event.type == .rightMouseUp {
            let menu = NSMenu()
            menu.addItem(withTitle: "打开主界面", action: #selector(menuOpenMain), keyEquivalent: "")
            menu.addItem(.separator())

            let pasteItem = NSMenuItem(title: "UU远程自动粘贴", action: #selector(menuTogglePaste), keyEquivalent: "")
            pasteItem.state = controller.pasteEnabled ? .on : .off
            menu.addItem(pasteItem)

            let midItem = NSMenuItem(title: "鼠标中键映射语音键", action: #selector(menuToggleMiddle), keyEquivalent: "")
            midItem.state = controller.middleKeyEnabled ? .on : .off
            menu.addItem(midItem)

            menu.addItem(.separator())
            menu.addItem(withTitle: "完全退出", action: #selector(menuQuit), keyEquivalent: "q")

            statusItem.menu = menu
            statusItem.button?.performClick(nil)
            statusItem.menu = nil
        } else {
            showMainWindow()
        }
    }

    @objc private func menuOpenMain() { showMainWindow() }
    @objc private func menuTogglePaste() { controller.setPasteEnabled(!controller.pasteEnabled) }
    @objc private func menuToggleMiddle() { controller.setMiddleKeyEnabled(!controller.middleKeyEnabled) }
    @objc private func menuQuit() {
        controller.stopAll()
        NSApp.terminate(nil)
    }

    private func setupMainWindow() {
        let rootView = MainView(
            app: controller,
            onHide: { [weak self] in
                self?.mainWindow.orderOut(nil)
                NSApp.setActivationPolicy(.accessory)
            },
            onExit: { [weak self] in
                self?.controller.stopAll()
                NSApp.terminate(nil)
            }
        )
        let hosting = NSHostingController(rootView: rootView)
        let win = NSWindow(contentViewController: hosting)
        win.title = "UU远程语音助手"
        win.styleMask = [.titled, .closable, .miniaturizable]
        win.titlebarAppearsTransparent = true
        win.backgroundColor = NSColor(calibratedRed: 244 / 255, green: 246 / 255, blue: 250 / 255, alpha: 1)
        win.isReleasedWhenClosed = false
        win.delegate = self
        win.center()
        mainWindow = win
    }

    func showMainWindow() {
        NSApp.setActivationPolicy(.regular)
        mainWindow.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        sender.orderOut(nil)
        NSApp.setActivationPolicy(.accessory)
        return false
    }
}

// MARK: - Entry Point

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()

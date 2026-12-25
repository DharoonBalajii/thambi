//
//  ConnectPhoneWindow.swift
//  leanring-buddy
//
//  "Connect phone": shows a single-use pairing code as a QR code for the Thambi Phone app, and
//  lists the phones on this account so one can be removed. The rules (addresses, reading answers,
//  the countdown) are in ThambiPhone.swift. The QR code is drawn on this Mac with Core Image. Below
//  them is "Send to my phone" (SendToPhoneView.swift).
//

import AppKit
import Combine
import CoreImage
import CoreImage.CIFilterBuiltins
import SwiftUI

// MARK: - Window

@MainActor
final class ConnectPhoneWindowController: NSObject, NSWindowDelegate {
    static let openNotification = Notification.Name("ThambiConnectPhoneOpen")

    private var window: NSWindow?
    private var model: ConnectPhoneModel?

    func show() {
        if window == nil {
            let model = ConnectPhoneModel()
            let newWindow = ConnectPhoneWindow(model: model, sync: .shared)
            newWindow.center()
            newWindow.delegate = self
            window = newWindow
            self.model = model
            model.start()
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        PhoneSync.shared.sync(.window)
    }

    func windowWillClose(_ notification: Notification) {
        // The code stops being polled for; it runs out by itself on the server.
        model?.stop()
        model = nil
        window = nil
    }
}

/// As tall as its content, which grows when sending to the phone is turned on. On a small screen it
/// scrolls.
@MainActor
final class ConnectPhoneWindow: NSWindow {
    init(model: ConnectPhoneModel, sync: PhoneSync) {
        let first = NSHostingView(rootView: ConnectPhoneView(model: model, sync: sync)).fittingSize.height
        super.init(contentRect: NSRect(x: 0, y: 0, width: ConnectPhoneView.width, height: Self.height(first, on: .main)),
                   styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
        title = "Connect phone"
        titlebarAppearsTransparent = true
        titleVisibility = .hidden
        isMovableByWindowBackground = true
        isReleasedWhenClosed = false
        backgroundColor = NSColor(DS.Colors.background)
        standardWindowButton(.miniaturizeButton)?.isHidden = true
        standardWindowButton(.zoomButton)?.isHidden = true
        let content = NSHostingView(rootView: ConnectPhoneContent(model: model, sync: sync) { [weak self] height in
            // Not in the middle of drawing the content that has just changed.
            Task { self?.fit(height) }
        })
        content.sizingOptions = []
        contentView = content
    }

    private static func height(_ content: CGFloat, on screen: NSScreen?) -> CGFloat {
        min(content.rounded(.up), (screen?.visibleFrame.height ?? 800) - 40)
    }

    /// The top edge stays where it is, unless the bottom would leave the screen.
    private func fit(_ content: CGFloat) {
        let screen = screen ?? .main, height = Self.height(content, on: screen)
        guard abs(height - frame.height) >= 1 else { return }
        var new = frame
        new.size.height = height
        new.origin.y = frame.maxY - height
        if let bottom = screen?.visibleFrame.minY { new.origin.y = max(new.origin.y, bottom) }
        setFrame(new, display: true)
    }
}

// MARK: - Model

@MainActor
final class ConnectPhoneModel: ObservableObject {
    @Published private(set) var code: ThambiPhone.PairCode?
    @Published private(set) var devices: [ThambiPhone.Device] = []
    @Published private(set) var problem: String?
    @Published private(set) var isMakingCode = false
    @Published private(set) var justConnected: ThambiPhone.Device?
    @Published private(set) var isSignedIn = true

    private var pollTask: Task<Void, Never>?
    /// Until the list was read once, a phone in it may have been connected for long.
    private var knowsDevices = false
    private var server: String { ThambiCloud.serverAddress }

    #if DEBUG
    /// Sample state for the design gallery: no network.
    static func preview(connected: Bool) -> ConnectPhoneModel {
        let model = ConnectPhoneModel()
        let now = Date()
        model.devices = [
            ThambiPhone.Device(id: 1, name: "Pixel 8", platform: "android", lastSeen: now.addingTimeInterval(-60), hasNotifications: true),
            ThambiPhone.Device(id: 2, name: "Android phone", platform: "android", lastSeen: now.addingTimeInterval(-3 * 86400), hasNotifications: false),
        ]
        if connected { model.justConnected = model.devices[0] } else { model.code = ThambiPhone.PairCode(code: "K7QPM-3XWHD", expiresAt: now.addingTimeInterval(272)) }
        return model
    }
    #endif

    func start() {
        isSignedIn = ThambiKeychain.read(.thambiCloud).map(ThambiCloud.isPlausibleToken) ?? false
        guard isSignedIn else { return }
        Task {
            await refreshDevices()
            await makeCode()
        }
    }

    /// The account was deleted, or the student signed in or out.
    func restart() {
        stop()
        (code, justConnected, problem, devices, knowsDevices) = (nil, nil, nil, [], false)
        start()
    }

    func stop() {
        pollTask?.cancel()
        pollTask = nil
    }

    func makeCode() async {
        guard !isMakingCode, let url = ThambiPhone.pairCodeURL(server: server) else { return }
        isMakingCode = true
        defer { isMakingCode = false }
        justConnected = nil
        switch await send("POST", url) {
        case let .success(data):
            guard let fresh = ThambiPhone.pairCode(from: data) else {
                problem = "Thambi Cloud sent a code that doesn't look right. Try again."
                return
            }
            code = fresh
            problem = nil
            watchForThePhone()
        case let .failure(message):
            code = nil
            problem = message
        }
    }

    func remove(_ device: ThambiPhone.Device) async {
        guard let url = ThambiPhone.deviceURL(server: server, id: device.id) else { return }
        switch await send("DELETE", url) {
        case .success:
            devices.removeAll { $0.id == device.id }
            if justConnected?.id == device.id { justConnected = nil }
            problem = nil
        case let .failure(message):
            problem = message
        }
    }

    /// Looks for a new phone every 3 seconds while the code is still good, so the window can say
    /// it worked. Stops when a phone joins, the code runs out or the window closes.
    private func watchForThePhone() {
        pollTask?.cancel()
        pollTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(3))
                guard let self, !Task.isCancelled else { return }
                guard let code = self.code, code.expiresAt > Date() else { return }
                let before = self.devices, knewDevices = self.knowsDevices
                await self.refreshDevices()
                if knewDevices, let joined = ThambiPhone.newlyConnected(before: before, after: self.devices).last {
                    // The code is used up now: the server deleted it.
                    self.justConnected = joined
                    self.code = nil
                    return
                }
            }
        }
    }

    private func refreshDevices() async {
        guard let url = ThambiPhone.devicesURL(server: server) else { return }
        if case let .success(data) = await send("GET", url), let list = ThambiPhone.devices(from: data) {
            devices = list
            knowsDevices = true
        }
    }

    private enum Reply { case success(Data), failure(String) }

    private func send(_ method: String, _ url: URL) async -> Reply {
        guard let token = ThambiKeychain.read(.thambiCloud), ThambiCloud.isPlausibleToken(token) else {
            isSignedIn = false
            return .failure("Sign in to your Thambi account first.")
        }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.timeoutInterval = 20
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if method == "POST" {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = Data("{}".utf8)
        }
        // Ephemeral and uncached, like every request that carries the token.
        let session = NetworkSession(for: .phone, use: .pairing, configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        do {
            let (data, response) = try await session.data(for: request)
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            if (200..<300).contains(status) { return .success(data) }
            if status == 401 { return .failure("Your sign-in has ended. Sign in again from the menu bar panel.") }
            let detail = String(decoding: data.prefix(2000), as: UTF8.self)
            return .failure(ThambiCloud.serverMessage(in: detail) ?? "Thambi Cloud couldn't do that just now (\(status)). Try again.")
        } catch {
            return .failure("Can't reach Thambi Cloud. Check your internet.")
        }
    }
}

// MARK: - View

/// The window's content. It says how tall it would like to be.
struct ConnectPhoneContent: View {
    let model: ConnectPhoneModel
    let sync: PhoneSync
    let onHeight: (CGFloat) -> Void

    var body: some View {
        ScrollView {
            ConnectPhoneView(model: model, sync: sync)
                .background(GeometryReader { content in
                    Color.clear
                        .onAppear { onHeight(content.size.height) }
                        .onChange(of: content.size.height) { _, new in onHeight(new) }
                })
        }
        .scrollBounceBehavior(.basedOnSize)
        .background(DS.Colors.background)
        // The content leaves room for the title bar itself.
        .ignoresSafeArea()
        .onReceive(NotificationCenter.default.publisher(for: ThambiAccount.changedNotification).receive(on: DispatchQueue.main)) { _ in model.restart() }
    }
}

struct ConnectPhoneView: View {
    static let width: CGFloat = 440

    @ObservedObject var model: ConnectPhoneModel
    @ObservedObject var sync = PhoneSync.shared
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var deviceToRemove: ThambiPhone.Device?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 4) {
                Text("Connect your phone").font(DS.Text.pageTitle).foregroundColor(DS.Colors.textPrimary)
                Text("Your exams, reminders and the notes Thambi writes here, on your phone too.")
                    .font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .padding(.top, 36)
            .padding(.bottom, 20)

            if model.isSignedIn {
                pairingArea
                phonesArea
            } else {
                signedOutArea
            }

            if let problem = model.problem {
                Text(problem)
                    .font(DS.Text.callout)
                    .foregroundColor(DS.Colors.destructiveText)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 12)
                    .transition(.opacity)
            }

            Text("The code works once, for 5 minutes. Each phone gets its own pass, so this Mac stays signed in.")
                .font(DS.Text.caption)
                .foregroundColor(DS.Colors.textTertiary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.top, 16)

            if model.isSignedIn || sync.isOn { Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1).padding(.vertical, 18) }
            SendToPhoneView(sync: sync, isSignedIn: model.isSignedIn)
        }
        .padding(.horizontal, 24)
        .padding(.bottom, 22)
        .frame(width: Self.width, alignment: .leading)
        .background(DS.Colors.background)
        .animation(reduceMotion ? nil : DS.Motion.fade, value: model.problem)
        .confirmationDialog(
            "Remove \(deviceToRemove?.name ?? "this phone")?",
            isPresented: Binding(get: { deviceToRemove != nil }, set: { if !$0 { deviceToRemove = nil } }),
            presenting: deviceToRemove
        ) { device in
            Button("Remove", role: .destructive) { Task { await model.remove(device) } }
            Button("Cancel", role: .cancel) {}
        } message: { _ in
            Text("It is signed out of Thambi and stops getting reminders. Its copy of your notes is deleted the next time it opens.")
        }
    }

    // MARK: Code

    @ViewBuilder
    private var pairingArea: some View {
        HStack(alignment: .top, spacing: 20) {
            qrBox
            VStack(alignment: .leading, spacing: 10) {
                if let joined = model.justConnected {
                    Label("\(joined.name) is connected", systemImage: "checkmark.circle.fill")
                        .font(DS.Text.headline)
                        .foregroundColor(DS.Colors.success)
                    Text(sync.isOn ? "Your exams and notes will appear on it after the next sync." : "To see your notes and exams on it, turn on Send to my phone below.")
                        .font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                    WindowButton(title: "Connect another phone", prominence: .secondary) { Task { await model.makeCode() } }
                } else {
                    step(1, "Open Thambi on your phone.")
                    step(2, "Tap Scan the code and point it here.")
                    if let code = model.code {
                        codeAndCountdown(code)
                    } else if model.isMakingCode {
                        ProgressView().controlSize(.small)
                    } else {
                        WindowButton(title: "Show a code", prominence: .primary) { Task { await model.makeCode() } }
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func step(_ number: Int, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Text("\(number)").font(DS.font(11, .medium)).monospacedDigit().foregroundColor(DS.Colors.textTertiary)
            Text(text).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary).fixedSize(horizontal: false, vertical: true)
        }
    }

    private func codeAndCountdown(_ code: ThambiPhone.PairCode) -> some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let expired = code.expiresAt <= context.date
            VStack(alignment: .leading, spacing: 6) {
                Text("Or type this code")
                    .font(DS.Text.label).foregroundColor(DS.Colors.textSecondary)
                Text(code.code)
                    .font(.system(size: 20, weight: .semibold, design: .monospaced))
                    .foregroundColor(expired ? DS.Colors.textTertiary : DS.Colors.textPrimary)
                    .strikethrough(expired)
                    .textSelection(.enabled)
                    .accessibilityLabel("Pairing code \(code.code.map(String.init).joined(separator: " "))")
                if expired {
                    HStack(spacing: 8) {
                        Text("This code has run out.").font(DS.Text.callout).foregroundColor(DS.Colors.textSecondary)
                        WindowButton(title: "New code", prominence: .primary) { Task { await model.makeCode() } }
                    }
                } else {
                    Text("Works for \(ThambiPhone.countdownText(until: code.expiresAt, now: context.date))")
                        .font(DS.Text.caption).monospacedDigit().foregroundColor(DS.Colors.textTertiary)
                }
            }
        }
    }

    /// The QR code always sits on white, in light and dark mode, so every phone camera reads it.
    @ViewBuilder
    private var qrBox: some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small * 2, style: .continuous)
        ZStack {
            shape.fill(Color.white)
            if let code = model.code, code.expiresAt > Date(), let image = QRCodeImage.make(code.qrText) {
                Image(decorative: image, scale: 1)
                    .interpolation(.none)
                    .resizable()
                    .frame(width: 150, height: 150)
                    .accessibilityLabel("QR code for the pairing code")
            } else {
                Image(systemName: model.justConnected == nil ? "qrcode" : "iphone")
                    .font(.system(size: 44, weight: .light))
                    .foregroundColor(Color.black.opacity(0.25))
            }
        }
        .frame(width: 170, height: 170)
        .overlay(shape.strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }

    // MARK: Phones

    @ViewBuilder
    private var phonesArea: some View {
        if !model.devices.isEmpty {
            VStack(alignment: .leading, spacing: 0) {
                Text("Phones on this account")
                    .font(DS.Text.label).foregroundColor(DS.Colors.textSecondary)
                    .padding(.top, 22).padding(.bottom, 6)
                ForEach(model.devices) { device in
                    HStack(spacing: 10) {
                        Image(systemName: "iphone").font(DS.font(13)).foregroundColor(DS.Colors.textSecondary)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(device.name).font(DS.Text.body).foregroundColor(DS.Colors.textPrimary)
                            Text(ThambiPhone.lastSeenText(device.lastSeen) + (device.hasNotifications ? ", reminders on" : ", reminders off"))
                                .font(DS.Text.caption).foregroundColor(DS.Colors.textTertiary)
                        }
                        Spacer(minLength: 8)
                        WindowButton(title: "Remove", prominence: .plain) { deviceToRemove = device }
                    }
                    .padding(.vertical, 6)
                    if device.id != model.devices.last?.id {
                        Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                    }
                }
            }
        }
    }

    private var signedOutArea: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Sign in to your Thambi account on this Mac first. Then come back here to show the code.")
                .font(DS.Text.body).foregroundColor(DS.Colors.textPrimary)
                .fixedSize(horizontal: false, vertical: true)
            WindowButton(title: "Sign in", prominence: .primary) {
                NotificationCenter.default.post(name: ThambiAccount.openSignInNotification, object: nil)
            }
        }
    }
}

// MARK: - QR code

nonisolated enum QRCodeImage {
    /// A crisp QR code for `text`, one pixel per module plus a 2-module quiet zone handled by the
    /// white box around it; the view scales it up without smoothing.
    static func make(_ text: String) -> CGImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        filter.correctionLevel = "M"
        guard let output = filter.outputImage else { return nil }
        let scaled = output.transformed(by: CGAffineTransform(scaleX: 8, y: 8))
        return CIContext(options: [.useSoftwareRenderer: false]).createCGImage(scaled, from: scaled.extent)
    }
}

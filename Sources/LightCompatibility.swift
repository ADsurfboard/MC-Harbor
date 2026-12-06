import AppKit
import Combine
import SwiftUI

enum HarborAppPhase { case active, inactive }
private struct HarborAppPhaseKey: EnvironmentKey { static let defaultValue = HarborAppPhase.inactive }

extension EnvironmentValues {
    var harborAppPhase: HarborAppPhase {
        get { self[HarborAppPhaseKey.self] }
        set { self[HarborAppPhaseKey.self] = newValue }
    }
}

extension View {
    func harborBackground<Background: View>(alignment: Alignment = .center,
        @ViewBuilder content: () -> Background) -> some View {
        background(content(), alignment: alignment)
    }

    func harborFill<S: Shape>(_ color: Color, in shape: S) -> some View {
        background(shape.fill(color))
    }

    func harborOverlay<Overlay: View>(alignment: Alignment = .center,
        @ViewBuilder content: () -> Overlay) -> some View {
        overlay(content(), alignment: alignment)
    }

    @ViewBuilder func harborHelp(_ title: String) -> some View {
        if #available(macOS 11, *) { help(title) }
        else { accessibility(hint: Text(title)) }
    }

    func harborAXLabel(_ title: String) -> some View { accessibility(label: Text(title)) }
    func harborAXLabel(_ title: Text) -> some View { accessibility(label: title) }
    func harborAXHint(_ title: String) -> some View { accessibility(hint: Text(title)) }

    @ViewBuilder func harborAXIdentifier(_ identifier: String) -> some View {
        if #available(macOS 11, *) { accessibilityIdentifier(identifier) }
        else { accessibility(identifier: identifier) }
    }

    @ViewBuilder func harborColorScheme(_ scheme: ColorScheme) -> some View {
        if #available(macOS 11, *) { preferredColorScheme(scheme) }
        else { environment(\.colorScheme, scheme) }
    }

    @ViewBuilder func harborSubmit(_ action: @escaping () -> Void) -> some View {
        if #available(macOS 12, *) { onSubmit { action() } }
        else { self }
    }

    @ViewBuilder func harborCopyable(_ enabled: Bool = true) -> some View {
        if #available(macOS 12, *), enabled { textSelection(.enabled) }
        else { self }
    }

    @ViewBuilder func harborControlSize(_ size: ControlSize) -> some View {
        if #available(macOS 11, *) { controlSize(size) }
        else { self }
    }

    func harborTask(id: some Equatable, _ action: @escaping @MainActor () async -> Void) -> some View {
        modifier(HarborViewTask(key: id, action: action))
    }

    func harborTask(_ action: @escaping @MainActor () async -> Void) -> some View {
        harborTask(id: false, action)
    }
}

struct HarborLink: View {
    let title: String
    let destination: URL
    init(_ title: String, destination: URL) { self.title = title; self.destination = destination }
    var body: some View {
        Button(title) { NSWorkspace.shared.open(destination) }
    }
}

extension Date {
    func harborDisplay(date: DateFormatter.Style = .medium, time: DateFormatter.Style = .short) -> String {
        DateFormatter.localizedString(from: self, dateStyle: date, timeStyle: time)
    }
}

extension FileHandle {
    func harborRead(upToCount count: Int) throws -> Data? {
        if #available(macOS 10.15.4, *) { return try read(upToCount: count) }
        var data = Data(count: count)
        let amount = data.withUnsafeMutableBytes { Darwin.read(fileDescriptor, $0.baseAddress, count) }
        guard amount >= 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        if amount == 0 { return nil }
        data.count = amount
        return data
    }

    func harborWrite(contentsOf data: Data) throws {
        if #available(macOS 10.15.4, *) { try write(contentsOf: data); return }
        try data.withUnsafeBytes { bytes in
            guard let start = bytes.baseAddress else { return }
            var offset = 0
            while offset < bytes.count {
                let count = Darwin.write(fileDescriptor, start.advanced(by: offset), bytes.count - offset)
                if count < 0 && errno == EINTR { continue }
                guard count > 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
                offset += count
            }
        }
    }

    func harborSeekToEnd() throws -> UInt64 {
        if #available(macOS 10.15.4, *) { return try seekToEnd() }
        let offset = lseek(fileDescriptor, 0, SEEK_END)
        guard offset >= 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        return UInt64(offset)
    }

    func harborReadToEnd() throws -> Data? {
        if #available(macOS 10.15.4, *) { return try readToEnd() }
        var data = Data()
        while let bytes = try harborRead(upToCount: 65_536), !bytes.isEmpty { data.append(bytes) }
        return data.isEmpty ? nil : data
    }
}

/// Keeps settings-search jumps and chat autoscroll working in Catalina's
/// hosted NSScrollView, where SwiftUI's ScrollViewReader is unavailable.
struct HarborScrollProxy {
    let move: (AnyHashable, UnitPoint) -> Void
    func scrollTo<ID: Hashable>(_ id: ID, anchor: UnitPoint = .top) { move(AnyHashable(id), anchor) }
}

private final class HarborScrollAnchors {
    let items = NSMapTable<NSObject, NSView>(keyOptions: .strongMemory, valueOptions: .weakMemory)
    func move(_ id: AnyHashable, to anchor: UnitPoint, retries: Int = 4) {
        let key = id as NSObject
        guard let view = items.object(forKey: key), let scroll = view.enclosingScrollView,
              let document = scroll.documentView else {
            if retries > 0 {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.04) { [weak self] in
                    self?.move(id, to: anchor, retries: retries - 1)
                }
            }
            return
        }
        let item = document.convert(view.bounds, from: view)
        let clip = scroll.contentView
        let y = document.isFlipped
            ? item.minY - (clip.bounds.height - item.height) * anchor.y
            : item.maxY - clip.bounds.height + (clip.bounds.height - item.height) * anchor.y
        let proposed = NSRect(x: clip.bounds.minX, y: y, width: clip.bounds.width, height: clip.bounds.height)
        clip.scroll(to: clip.constrainBoundsRect(proposed).origin)
        scroll.reflectScrolledClipView(clip)
    }
}

private struct HarborScrollAnchorsKey: EnvironmentKey {
    static let defaultValue: HarborScrollAnchors? = nil
}

private extension EnvironmentValues {
    var harborScrollAnchors: HarborScrollAnchors? {
        get { self[HarborScrollAnchorsKey.self] }
        set { self[HarborScrollAnchorsKey.self] = newValue }
    }
}

struct HarborScrollReader<Content: View>: View {
    let content: (HarborScrollProxy) -> Content
    @State private var anchors = HarborScrollAnchors()
    init(@ViewBuilder content: @escaping (HarborScrollProxy) -> Content) { self.content = content }
    var body: some View {
        if #available(macOS 11, *) {
            ScrollViewReader { proxy in content(HarborScrollProxy { proxy.scrollTo($0, anchor: $1) }) }
        } else {
            content(HarborScrollProxy { anchors.move($0, to: $1) }).environment(\.harborScrollAnchors, anchors)
        }
    }
}

extension View {
    func harborScrollID<ID: Hashable>(_ id: ID) -> some View {
        self.id(id).background(HarborScrollAnchor(id: AnyHashable(id)))
    }
}

private struct HarborScrollAnchor: NSViewRepresentable {
    let id: AnyHashable
    @Environment(\.harborScrollAnchors) private var anchors
    func makeNSView(context: Context) -> NSView { NSView() }
    func updateNSView(_ view: NSView, context: Context) {
        anchors?.items.setObject(view, forKey: id as NSObject)
    }
}

private struct HarborViewTask<Key: Equatable>: ViewModifier {
    let key: Key
    let action: @MainActor () async -> Void
    @State private var running: Task<Void, Never>?
    @State private var visible = false

    func body(content: Content) -> some View {
        content
            .onAppear { visible = true; restart() }
            .harborOnChange(of: key) { _, _ in if visible { restart() } }
            .onDisappear { visible = false; running?.cancel(); running = nil }
    }

    private func restart() {
        running?.cancel()
        running = Task { @MainActor in await action() }
    }
}

@propertyWrapper
struct HarborStored<Value>: DynamicProperty {
    let key: String
    @State private var value: Value

    init(wrappedValue: Value, _ key: String) {
        self.key = key
        _value = State(initialValue: UserDefaults.standard.object(forKey: key) as? Value ?? wrappedValue)
    }

    var wrappedValue: Value {
        get { value }
        nonmutating set {
            value = newValue
            UserDefaults.standard.set(newValue, forKey: key)
        }
    }

    var projectedValue: Binding<Value> {
        Binding(get: { wrappedValue }, set: { wrappedValue = $0 })
    }
}

private final class HarborOwnedStorage<Object: ObservableObject> {
    private let make: () -> Object
    private var instance: Object?
    init(_ make: @escaping () -> Object) { self.make = make }
    var value: Object {
        if let instance { return instance }
        let object = make()
        instance = object
        return object
    }
}

private final class HarborObjectRelay: ObservableObject {
    private var subscription: AnyCancellable?
    private var observed: ObjectIdentifier?

    func observe<Object: ObservableObject>(_ object: Object) {
        let identity = ObjectIdentifier(object)
        guard identity != observed else { return }
        observed = identity
        subscription = object.objectWillChange.sink { [weak self] _ in self?.objectWillChange.send() }
    }
}

@propertyWrapper
struct HarborOwnedObject<Object: ObservableObject>: DynamicProperty {
    @State private var storage: HarborOwnedStorage<Object>
    @ObservedObject private var relay = HarborObjectRelay()

    init(wrappedValue: @autoclosure @escaping () -> Object) {
        _storage = State(initialValue: HarborOwnedStorage(wrappedValue))
    }

    var wrappedValue: Object { storage.value }
    var projectedValue: ObservedObject<Object>.Wrapper {
        ObservedObject(wrappedValue: wrappedValue).projectedValue
    }

    mutating func update() { relay.observe(wrappedValue) }
}

struct HarborRows<Content: View>: View {
    var alignment: HorizontalAlignment
    var spacing: CGFloat?
    let content: Content

    init(alignment: HorizontalAlignment = .center, spacing: CGFloat? = nil, @ViewBuilder content: () -> Content) {
        self.alignment = alignment
        self.spacing = spacing
        self.content = content()
    }

    var body: some View {
        if #available(macOS 11, *) {
            LazyVStack(alignment: alignment, spacing: spacing) { content }
        } else {
            VStack(alignment: alignment, spacing: spacing) { content }
        }
    }
}

struct HarborTiles<Content: View>: View {
    var minimum: CGFloat
    var maximum: CGFloat
    var gap: CGFloat
    var spacing: CGFloat
    let content: Content

    init(minimum: CGFloat, maximum: CGFloat = .infinity, gap: CGFloat = 12, spacing: CGFloat = 12,
         @ViewBuilder content: () -> Content) {
        self.minimum = minimum
        self.maximum = maximum
        self.gap = gap
        self.spacing = spacing
        self.content = content()
    }

    var body: some View {
        if #available(macOS 11, *) {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: minimum, maximum: maximum), spacing: gap)],
                      spacing: spacing) { content }
        } else {
            VStack(spacing: spacing) { content }
        }
    }
}

struct HarborLabel: View {
    let title: String
    let systemImage: String
    init(_ title: String, systemImage: String) { self.title = title; self.systemImage = systemImage }
    var body: some View {
        HStack(spacing: 5) {
            HarborSymbol(systemName: systemImage).accessibility(hidden: true)
            Text(title)
        }
    }
}

extension Button where Label == HarborLabel {
    init(_ title: String, systemImage: String, action: @escaping () -> Void) {
        self.init(action: action) { HarborLabel(title, systemImage: systemImage) }
    }
}

struct HarborMenu<Contents: View, Caption: View>: View {
    let contents: Contents
    let caption: Caption
    @State private var showing = false

    init(@ViewBuilder content: () -> Contents, @ViewBuilder label: () -> Caption) {
        contents = content()
        caption = label()
    }

    var body: some View {
        Button { showing.toggle() } label: { caption }
            .popover(isPresented: $showing) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 8) { contents }
                        .buttonStyle(HarborPopoverCommand(close: { showing = false }))
                        .padding(14).frame(minWidth: 190)
                }
                .frame(maxHeight: 320)
            }
    }
}

extension HarborMenu where Caption == Text {
    init(_ title: String, @ViewBuilder content: () -> Contents) {
        self.init(content: content) { Text(title) }
    }
}

private struct HarborPopoverCommand: PrimitiveButtonStyle {
    let close: () -> Void
    func makeBody(configuration: Configuration) -> some View {
        Button {
            close()
            configuration.trigger()
        } label: {
            configuration.label
                .frame(maxWidth: .infinity, alignment: .leading)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

struct HarborDisclosure<Contents: View>: View {
    let title: String
    let contents: Contents
    private let state: Binding<Bool>?
    @State private var expanded = false

    init(_ title: String, isExpanded: Binding<Bool>? = nil, @ViewBuilder content: () -> Contents) {
        self.title = title
        state = isExpanded
        contents = content()
    }

    var body: some View {
        let visible = state ?? $expanded
        return VStack(alignment: .leading, spacing: 8) {
            Button { visible.wrappedValue.toggle() } label: {
                HStack(spacing: 6) {
                    Text(visible.wrappedValue ? "▾" : "▸").accessibility(hidden: true)
                    Text(title)
                }
            }
            .buttonStyle(HarborBareButtonStyle())
            if visible.wrappedValue { contents }
        }
    }
}

struct HarborProgress: View {
    let value: Double?
    init(value: Double? = nil) { self.value = value }
    var body: some View {
        if let value {
            GeometryReader { geometry in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.primary.opacity(0.12))
                    Capsule().fill(Color.accentColor)
                        .frame(width: geometry.size.width * (value.isFinite ? min(1, max(0, value)) : 0))
                }
            }
            .frame(height: 4)
        } else {
            Text("…").font(.system(size: 14, weight: .semibold)).accessibility(label: Text("处理中"))
        }
    }
}

struct HarborColorPicker: NSViewRepresentable {
    let title: String
    @Binding var selection: Color
    init(_ title: String, selection: Binding<Color>, supportsOpacity: Bool = false) {
        self.title = title
        _selection = selection
    }

    func makeCoordinator() -> Coordinator { Coordinator(selection: $selection) }
    func makeNSView(context: Context) -> NSColorWell {
        let view = NSColorWell()
        view.target = context.coordinator
        view.action = #selector(Coordinator.changed(_:))
        view.setAccessibilityLabel(title)
        return view
    }
    func updateNSView(_ view: NSColorWell, context: Context) {
        context.coordinator.selection = $selection
        view.color = selection.harborNativeColor
    }

    final class Coordinator: NSObject {
        var selection: Binding<Color>
        init(selection: Binding<Color>) { self.selection = selection }
        @objc func changed(_ sender: NSColorWell) { selection.wrappedValue = Color(harborRGB: sender.color) }
    }
}

struct HarborTextEditor: NSViewRepresentable {
    @Binding var text: String
    func makeCoordinator() -> Coordinator { Coordinator(text: $text) }

    func makeNSView(context: Context) -> NSScrollView {
        let scroll = NSScrollView()
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        let editor = NSTextView()
        editor.drawsBackground = false
        editor.isRichText = false
        editor.isAutomaticQuoteSubstitutionEnabled = false
        editor.isAutomaticDashSubstitutionEnabled = false
        editor.font = .systemFont(ofSize: 12)
        editor.textContainerInset = NSSize(width: 7, height: 7)
        editor.isVerticallyResizable = true
        editor.autoresizingMask = [.width]
        editor.textContainer?.widthTracksTextView = true
        editor.delegate = context.coordinator
        scroll.documentView = editor
        return scroll
    }

    func updateNSView(_ view: NSScrollView, context: Context) {
        context.coordinator.text = $text
        if let editor = view.documentView as? NSTextView, editor.string != text {
            editor.string = text
        }
    }

    final class Coordinator: NSObject, NSTextViewDelegate {
        var text: Binding<String>
        init(text: Binding<String>) { self.text = text }
        func textDidChange(_ notification: Notification) {
            if let editor = notification.object as? NSTextView { text.wrappedValue = editor.string }
        }
    }
}

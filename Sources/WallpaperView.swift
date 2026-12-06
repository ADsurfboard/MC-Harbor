import AppKit
import AVFoundation
import QuartzCore
import SwiftUI

struct HarborWallpaperView: View {
    let settings: WallpaperSettings
    let appearance: HarborAppearance
    let pauseWhenInactive: Bool
    var animationEnabled:Bool=true
    @State private var videoPoster: NSImage?
    @State private var posterPath: String?

    @Environment(\.accessibilityReduceMotion) private var systemReduceMotion
    @Environment(\.harborReduceMotion) private var customReduceMotion
    private var reduceMotion: Bool { systemReduceMotion || customReduceMotion }
    @Environment(\.harborAppPhase) private var scenePhase

    private var lowPower: Bool {
        if #available(macOS 12, *) { return ProcessInfo.processInfo.isLowPowerModeEnabled }
        return false
    }

    private var isAnimating: Bool {
        animationEnabled && !reduceMotion
            && !lowPower
            && (!pauseWhenInactive || scenePhase == .active)
    }

    var body: some View {
        GeometryReader { geometry in
            ZStack {
                if settings.backdropBlur > 0.05 {
                    AdjustableBackdropBlur(radius: settings.backdropBlur)
                }

                matteBackdrop
                    .opacity(1 - clampedTransparency)

                ZStack {
                    switch settings.kind {
                    case .harbor:
                        HarborAmbientWallpaper(appearance: appearance)
                    case .image:
                        staticWallpaper
                    case .video:
                        videoWallpaper
                    }

                    overlayColor
                        .opacity(settings.dimming)
                }
                .scaleEffect(1 + min(settings.blur, 18) / 420)
                .blur(radius: settings.kind == .harbor ? 0 : settings.blur)
                .opacity(wallpaperOpacity)
            }
            .frame(width: geometry.size.width, height: geometry.size.height)
            .clipped()
        }
        .edgesIgnoringSafeArea(.all)
        .accessibility(hidden:true)
        .harborTask(id: staticVideoPath) {
            videoPoster = nil
            posterPath = nil
            guard let path = staticVideoPath else { return }
            let item = LibraryWallpaper(id: path, name: "", path: path, kind: .video, owned: false)
            guard let poster = await WallpaperThumbnails.presentation(item, pixels: 1440), !Task.isCancelled else { return }
            posterPath = path
            videoPoster = poster
        }
    }

    @ViewBuilder
    private var staticWallpaper: some View {
        if let path = settings.filePath,
           let image = HarborImageCache.original(path) {
            Image(nsImage: image)
                .resizable()
                .scaledToFill()
                .edgesIgnoringSafeArea(.all)
        } else {
            HarborAmbientWallpaper(appearance: appearance)
        }
    }

    @ViewBuilder
    private var videoWallpaper: some View {
        if animationEnabled, let path = settings.filePath,
           FileManager.default.fileExists(atPath: path) {
            LoopingVideoView(
                url: URL(fileURLWithPath: path),
                isPlaying: isAnimating
            )
            .edgesIgnoringSafeArea(.all)
        } else if let videoPoster, posterPath == settings.filePath {
            Image(nsImage: videoPoster).resizable().scaledToFill().edgesIgnoringSafeArea(.all)
        } else {
            HarborAmbientWallpaper(appearance: appearance)
        }
    }

    private var staticVideoPath: String? {
        settings.kind == .video && !animationEnabled ? settings.filePath : nil
    }

    private var overlayColor: Color {
        switch appearance {
        case .dark:
            return HarborPalette.night
        case .light, .theme:
            return Color.white
        case .ultraClear:
            return HarborPalette.night
        }
    }

    private var wallpaperOpacity: Double {
        let userOpacity = 1 - clampedTransparency
        switch (settings.kind, appearance) {
        case (.harbor, _):
            return userOpacity
        case (_, .dark):
            return 0.85 * userOpacity
        case (_, .light), (_, .theme):
            return 0.75 * userOpacity
        case (_, .ultraClear):
            return 0.6 * userOpacity
        }
    }

    private var clampedTransparency: Double {
        max(0, min(1, settings.transparency))
    }

    private var matteBackdrop: some View {
        LinearGradient(
            colors: {
                switch appearance {
                case .dark:
                    return [Color(hex: 0x111613), Color(hex: 0x29352E)]
                case .light, .theme:
                    return [Color(hex: 0xEEF3F2), Color(hex: 0xC9D6D5)]
                case .ultraClear:
                    return [Color(hex: 0x18221C), Color(hex: 0x3B4840)]
                }
            }(),
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }
}

struct AdjustableBackdropBlur: NSViewRepresentable {
    let radius: Double

    func makeNSView(context: Context) -> BackdropBlurHostView {
        let view = BackdropBlurHostView()
        view.update(radius: radius)
        return view
    }

    func updateNSView(_ nsView: BackdropBlurHostView, context: Context) {
        nsView.update(radius: radius)
    }
}

final class BackdropBlurHostView: NSVisualEffectView {
    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        material = .underWindowBackground
        blendingMode = .behindWindow
        state = .active
        isEmphasized = false
    }

    required init?(coder: NSCoder) {
        nil
    }

    func update(radius: Double) {
        let clampedRadius = max(0, min(48, radius))
        isHidden = clampedRadius <= 0.05
        alphaValue = min(1, clampedRadius / 40)
    }
}

struct HarborAmbientWallpaper: View {
    let appearance: HarborAppearance

    var body: some View {
        LinearGradient(
            colors: appearance.isLight
                ? [Color(hex: 0xF4F6F7), Color(hex: 0xE6EEF0), Color(hex: 0xEBE9E4)]
                : [Color(hex: 0x1E262D), Color(hex: 0x152124), Color(hex: 0x211F27)],
            startPoint: .topLeading,
            endPoint: .bottomTrailing)
    }
}

struct LoopingVideoView: NSViewRepresentable {
    let url: URL
    let isPlaying: Bool

    func makeCoordinator() -> Coordinator {
        Coordinator()
    }

    func makeNSView(context: Context) -> VideoSurfaceView {
        let view = VideoSurfaceView()
        context.coordinator.configure(url: url, surface: view)
        context.coordinator.setPlaying(isPlaying)
        return view
    }

    func updateNSView(_ nsView: VideoSurfaceView, context: Context) {
        if context.coordinator.currentURL != url {
            context.coordinator.configure(url: url, surface: nsView)
        }
        context.coordinator.setPlaying(isPlaying)
    }

    static func dismantleNSView(_ nsView: VideoSurfaceView, coordinator: Coordinator) {
        coordinator.stop()
        nsView.playerLayer.player = nil
    }

    final class Coordinator {
        var player: AVQueuePlayer?
        var looper: AVPlayerLooper?
        var currentURL: URL?
        private var securityScoped = false
        private var playing: Bool?

        func configure(url: URL, surface: VideoSurfaceView) {
            stop()
            surface.playerLayer.player = nil
            currentURL = url
            securityScoped = url.startAccessingSecurityScopedResource()
            let item = AVPlayerItem(url: url)
            let queue = AVQueuePlayer()
            queue.isMuted = true
            queue.actionAtItemEnd = .advance
            queue.preventsDisplaySleepDuringVideoPlayback = false
            let looper = AVPlayerLooper(player: queue, templateItem: item)
            player = queue
            self.looper = looper
            surface.playerLayer.player = queue
            surface.playerLayer.videoGravity = .resizeAspectFill
        }

        func setPlaying(_ shouldPlay: Bool) {
            guard playing != shouldPlay else { return }
            playing = shouldPlay
            if shouldPlay {
                player?.play()
            } else {
                player?.pause()
            }
        }

        func stop() {
            playing = nil
            player?.pause()
            looper?.disableLooping()
            looper = nil
            player?.removeAllItems()
            player = nil
            if securityScoped, let currentURL {
                currentURL.stopAccessingSecurityScopedResource()
            }
            securityScoped = false
            currentURL = nil
        }

        deinit {
            stop()
        }
    }
}

final class VideoSurfaceView: NSView {
    let playerLayer = AVPlayerLayer()

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layer = playerLayer
    }

    required init?(coder: NSCoder) {
        nil
    }

    override func layout() {
        super.layout()
        playerLayer.frame = bounds
    }
}

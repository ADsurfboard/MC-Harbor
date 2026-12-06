import AppKit
import AVFoundation
import SwiftUI

enum WelcomeVoice:String,Codable,CaseIterable,Identifiable {
    case female,male,female2,male2
    var id:String{rawValue}
    var title:String{switch self{case .female:return "女声 · Clara";case .male:return "男声 · Adam";case .female2:return "女声 2 · Clara";case .male2:return "男声 2 · Morgan"}}
    var resource:String{switch self{case .female:return "welcome";case .male:return "welcome-male";case .female2:return "welcome-female2";case .male2:return "welcome-male2"}}
    var url:URL?{let root=NativePaths.resources;let path=root.appendingPathComponent(resource+".mp3");return FileManager.default.fileExists(atPath:path.path) ? path:nil}
    var duration:Double{guard let url,let player=try? AVAudioPlayer(contentsOf:url) else{return 0};return player.duration}
}
@MainActor final class WelcomeAudio:ObservableObject {
    private var player:AVAudioPlayer?
    func play(_ voice:WelcomeVoice,volume:Double){player?.stop();guard let url=voice.url else{return};player=try? AVAudioPlayer(contentsOf:url);player?.volume=Float(max(0,min(1,volume)));player?.prepareToPlay();player?.play()}
    func stop(){guard let old=player else{return};player=nil;old.setVolume(0,fadeDuration:0.2);DispatchQueue.main.asyncAfter(deadline:.now() + 0.25){old.stop()}}
}
struct WelcomeSequence: View {
    @ObservedObject var model: LauncherModel
    @HarborOwnedObject private var audio = WelcomeAudio()

    var body: some View {
        ZStack {
            Color(hex: 0x101B16).edgesIgnoringSafeArea(.all)
            VStack(spacing: 15) {
                ShengganMark().frame(width: 48, height: 56)
                Text("欢迎，" + model.preferences.username).font(.system(size: 30, weight: .semibold))
                Button("进入启动器", action: finish).buttonStyle(HarborBareButtonStyle())
            }
            .foregroundColor(.white)
        }
        .harborTask {
            let prefs = model.preferences
            if prefs.voiceEnabled { audio.play(prefs.welcomeVoice, volume: prefs.introVolume) }
            let duration = prefs.voiceEnabled ? max(prefs.introDuration, prefs.welcomeVoice.duration) : 1.6
            try? await HarborDelay.sleep(seconds: duration)
            if !Task.isCancelled { finish() }
        }
        .onDisappear { audio.stop() }
    }

    private func finish() { audio.stop(); model.showIntro = false }
}

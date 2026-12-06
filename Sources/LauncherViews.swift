import AppKit
import QuartzCore
import SwiftUI

struct LauncherRoot:View {
    @ObservedObject var model:LauncherModel
    @State private var phase: HarborAppPhase = .inactive
    private var presented:Bool{model.inspectedGame != nil || model.modal != nil}

    var body:some View {
        let theme=HarborTheme(appearance:model.appearance,style:model.themeRuntime)
        GeometryReader{geometry in
            ZStack {
                NativeBackdrop(model:model)
                HStack(spacing:0){NativeSidebar(model:model);VStack(spacing:0){topBar;Group{switch model.section{case .library:NativeLibraryView(model:model);case .downloads:NativeDownloadsView(model:model);case .collections:ModCollectionsView(model:model);case .accounts:NativeAccountsView(model:model);case .multiplayer:NativeMultiplayerView(model:model,connection:model.sakura);case .friends:NativeFriendsView(model:model,social:model.social);case .settings:NativeSettingsView(model:model)}}.frame(maxWidth:.infinity,maxHeight:.infinity)}}
                    .opacity(model.showIntro ? 0:1)
                    .allowsHitTesting(!presented && !model.showIntro)
                    .accessibility(hidden:presented || model.showIntro)
                if presented {
                    ModalFluidBackdrop(color:model.themeRuntime.effects,dark:model.appearance == .dark)
                        .contentShape(Rectangle()).allowsHitTesting(true)
                        .onTapGesture{if case .worldEditor = model.modal {}else if model.modal != nil{model.modal=nil}else{model.inspectedGame=nil}}
                        .transition(.opacity)
                }
                if let game=model.inspectedGame {
                    InstanceWorkspace(model:model,game:game)
                        .frame(maxWidth:1120,maxHeight:.infinity)
                        .padding(.horizontal,28).padding(.top,52).padding(.bottom,28)
                        .allowsHitTesting(model.modal==nil)
                        .accessibility(hidden:model.modal != nil)
                        .zIndex(2)
                }
                if let modal=model.modal{HarborModalHost(model:model,modal:modal,available:geometry.size).id(modal.id).zIndex(3)}
                if let toast=model.toastMessage {VStack{Spacer();HStack{Spacer();HarborToast(message:toast,appearance:model.appearance)}}.padding(24).transition(model.preferences.performanceMode ? .identity:.scale(scale:0.96,anchor:.bottom).combined(with:.opacity).combined(with:.move(edge:.bottom))).zIndex(4)}
                if model.downloadNotice != nil{VStack{DownloadStartedNotice(model:model);Spacer()}.padding(24).transition(model.preferences.performanceMode ? .identity:.scale(scale:0.94,anchor:.top).combined(with:.move(edge:.top)).combined(with:.opacity)).zIndex(5)}
                if model.showIntro {WelcomeSequence(model:model).transition(.opacity).zIndex(5)}
            }
        }
        .foregroundColor(theme.primaryText)
        .buttonStyle(HarborButtonStyle())
        .harborColorScheme(model.appearance.isLight ? .light:.dark)
        .accentColor(model.controlTint)
        .environment(\.harborAccent,model.themeRuntime.effects)
        .environment(\.harborClarity,model.surfaceClarity)
        .environment(\.harborFrosted,model.preferences.frostedGlass)
        .environment(\.harborAppearance,model.appearance)
        .environment(\.harborThemeRuntime,model.themeRuntime)
        .environment(\.harborAppPhase, phase)
        .environment(\.harborReduceMotion, model.preferences.reduceMotion)
        .environment(\.harborPerformanceMode, true)
        .transaction { $0.animation = nil; $0.disablesAnimations = true }
        .alert(isPresented: Binding(get: { model.errorMessage != nil },
                                    set: { if !$0 { model.errorMessage = nil } })) {
            Alert(title: Text(HarborBrand.name), message: Text(model.errorMessage ?? ""),
                  dismissButton: .default(Text("好")) { model.errorMessage = nil })
        }
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.willTerminateNotification)){_ in model.terracotta.stop(synchronous:true);model.sakura.stop();model.social.chat.disconnect();model.social.flush();model.flushPreferences()}
        .onAppear { model.social.connectIfConfigured(); phase = NSApp.isActive ? .active : .inactive }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in phase = .active }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.willResignActiveNotification)) { _ in phase = .inactive }
        .harborDropFiles{urls in for url in urls{model.importPack(url)}}
        .harborOnChange(of:model.section){_,_ in model.search="";HarborAudio.shared.play(.navigate)}
        .harborOnChange(of:model.inspectedGame?.id){old,new in HarborAudio.shared.play(new == nil ? .close:.open)}
        .harborOnChange(of:model.modal?.id){old,new in HarborAudio.shared.play(new == nil ? .close:.open)}
        .harborOnChange(of:model.errorMessage){_,message in if message != nil{HarborAudio.shared.play(.error)}}
    }
    private var topBar:some View {
        HStack(spacing:16){Text(model.section.title).font(.system(size:13,weight:.semibold));Spacer();if let work=model.works.first(where:{$0.active}){HarborActivityIndicator().harborControlSize(.mini);Text(work.title).font(.system(size:11)).harborSecondaryText().lineLimit(1)};Button{model.scan()}label:{HarborSymbol(systemName:"arrow.clockwise").font(.system(size:12))}.buttonStyle(HarborBareButtonStyle()).harborHelp("刷新")}
            .padding(.horizontal,28).frame(height:54).background(WindowDragRegion())
    }
}
struct NativeSidebar:View {
    @ObservedObject var model:LauncherModel
    var body:some View {
        let theme=HarborTheme(appearance:model.appearance,style:model.themeRuntime)
        VStack(alignment:.leading,spacing:12){
            HStack(spacing:11){HarborMonogram().frame(width:27,height:32);Text(HarborBrand.shortName).font(.system(size:18,weight:.semibold)).lineLimit(1).minimumScaleFactor(0.78).foregroundColor(theme.primaryText)}.accessibilityElement(children:.ignore).harborAXLabel(HarborBrand.name).padding(.horizontal,12).padding(.top,28).padding(.bottom,34)
            ForEach(NativeSection.allCases){section in
                Button{withAnimation(.easeInOut(duration:0.2)){model.inspectedGame=nil;model.section=section}}label:{HStack(spacing:12){HarborSymbol(systemName:section.icon).font(.system(size:16,weight:.medium)).frame(width:24);Text(section.title).font(.system(size:14,weight:.medium));Spacer();if section == .friends{FriendUnreadBadge(chat:model.social.chat)};if section == .library{Text("\(model.games.count)").font(.system(size:11,design:.monospaced)).foregroundColor(theme.secondaryText)}}.padding(.horizontal,14).frame(height:47).contentShape(RoundedRectangle(cornerRadius:16)).harborBackground {if model.section==section{HarborMaterial(shape:RoundedRectangle(cornerRadius:16),appearance:model.appearance,interactive:true)}}}.buttonStyle(HarborPressButtonStyle(pressedScale:0.96,pressedOffset:0))
            }
            Spacer()
            Button{model.inspectedGame=nil;model.section = .accounts}label:{HStack(spacing:11){Group{if let account=model.selectedAccount{MinecraftAvatar(model:model,account:account).frame(width:28,height:28)}else{HarborSymbol(systemName:"person.crop.circle").font(.system(size:24,weight:.ultraLight))}};VStack(alignment:.leading,spacing:3){Text(model.selectedAccount?.name ?? model.preferences.username).font(.system(size:12,weight:.medium));Text(model.selectedAccount == nil ? "未选择游戏账号":model.selectedAccount?.kind == "microsoft" ? "Microsoft":model.selectedAccount?.kind == "authlibInjector" ? "第三方认证":"离线账号").font(.system(size:10)).foregroundColor(theme.secondaryText)};Spacer()}.padding(13).harborGlass(appearance:model.appearance,radius:18,interactive:true)}.buttonStyle(HarborPressButtonStyle(pressedScale:0.97,pressedOffset:0))
        }.padding(16).frame(width: 210)
            .harborBackground {
                HarborSidebarMaterial(light: model.appearance.isLight)
                    .overlay(theme.sidebarTint.opacity(0.45))
                    .edgesIgnoringSafeArea(.top)
            }
            .harborOverlay(alignment: .trailing) {
                Rectangle().fill(theme.primaryText.opacity(0.09)).frame(width: 1).allowsHitTesting(false)
            }
    }
}
struct NativeLibraryView:View {
    @ObservedObject var model:LauncherModel
    var body:some View {
        ScrollView{
            VStack(alignment:.leading,spacing:24){
                HStack(alignment:.bottom){VStack(alignment:.leading,spacing:6){Text("游戏库").font(.system(size:34,weight:.semibold));Text("\(model.games.count) 个游戏").font(.system(size:12)).harborSecondaryText()};Spacer();Button{model.importPack()}label:{HarborSymbol(systemName:"square.and.arrow.down")}.buttonStyle(HarborButtonStyle()).harborControlSize(.regular).harborHelp("导入整合包");Button{model.section = .downloads}label:{HarborLabel("安装",systemImage:"plus")}.buttonStyle(HarborButtonStyle(prominent:true)).harborControlSize(.regular)}
                if let game=model.selected{FeaturedWorld(model:model,game:game)}
                HStack(spacing:12){TextField("搜索游戏",text:$model.search).textFieldStyle(.plain).font(.system(size:13));HarborSymbol(systemName:"magnifyingglass").foregroundColor(.secondary)}.padding(13).harborFill(Color.primary.opacity(0.045),in:RoundedRectangle(cornerRadius:14))
                if model.filteredGames.isEmpty{HarborEmptyState(icon:"square.stack.3d.up",title:"暂无游戏",detail:"",appearance:model.appearance)}
                HarborTiles(minimum:300,maximum:480,gap:14,spacing:14){ForEach(model.filteredGames){game in
                    Button{withAnimation(.easeOut(duration:0.2)){model.preferences.selectedGame=game.id}}label:{HStack(spacing:14){WorldIcon(game:model.artworkGame(game)).frame(width:46,height:46);VStack(alignment:.leading,spacing:6){Text(model.displayName(game)).font(.system(size:14,weight:.medium)).lineLimit(1);Text(game.version+" · "+game.loader).font(.system(size:11)).harborSecondaryText().lineLimit(1)};Spacer(minLength:0);if model.preferences.favorites.contains(game.id){HarborSymbol(systemName:"star.fill").font(.system(size:10)).foregroundColor(.secondary)};Color.clear.frame(width:38,height:38)}.padding(16).frame(maxWidth:.infinity,alignment:.leading).harborBackground {ZStack{HarborMaterial(shape:RoundedRectangle(cornerRadius:19),appearance:model.appearance);if model.selected?.id==game.id{RoundedRectangle(cornerRadius:19).fill(model.controlTint.opacity(0.08))}}}.overlay(RoundedRectangle(cornerRadius:19).stroke(model.selected?.id==game.id ? model.controlTint.opacity(0.6):(model.themeRuntime.border ?? Color.white.opacity(0.2)),lineWidth:0.7)).contentShape(RoundedRectangle(cornerRadius:19))}.buttonStyle(HarborPressButtonStyle(pressedScale:0.98,pressedOffset:0)).harborOverlay(alignment: .trailing) {InstanceMoreButton{model.inspectedGame=game}.padding(.trailing,16)}.contextMenu{Button("启动"){model.launch(game)};if model.running.contains(game.id){Button("关闭游戏"){model.stopGame(game)}};Button("管理"){model.inspectedGame=game};Button("更换图标…"){model.chooseInstanceIcon(game)};Button("创建实例快捷方式…"){model.createInstanceShortcut(game)};Button(model.preferences.favorites.contains(game.id) ? "取消收藏":"收藏"){model.favorite(game)};Button("打开目录"){model.open(game.runDirectory)};Divider();Button("删除实例…"){model.deleteInstance(game)}.disabled(model.running.contains(game.id))}
                }}
            }.padding(.horizontal,28).padding(.top,14).padding(.bottom,28)
        }.harborHideScrollIndicators()
    }
}
struct FeaturedWorld: View {
    @ObservedObject var model: LauncherModel
    let game: GameInstance

    private var running: Bool { model.running.contains(game.id) }

    var body: some View {
        HStack(spacing: 16) {
            VStack(alignment: .leading, spacing: 0) {
                Text(game.loader)
                    .font(.system(size: 11, weight: .medium))
                    .harborSecondaryText()
                Text(model.displayName(game))
                    .font(.system(size: 36, weight: .semibold))
                    .tracking(-0.9)
                    .lineLimit(2)
                    .minimumScaleFactor(0.76)
                    .padding(.top, 6)
                Text(game.version)
                    .font(.system(size: 12, design: .monospaced))
                    .harborSecondaryText()
                    .padding(.top, 4)
                Spacer(minLength: 8)
                actions
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            WorldIcon(game: model.artworkGame(game))
                .frame(width: 104, height: 104)
                .padding(18)
        }
        .padding(.horizontal, 25)
        .padding(.vertical, 20)
        .frame(height: 214)
        .harborGlass(appearance: model.appearance, radius: 24, interactive: true)
        .accessibilityElement(children: .contain)
    }

    private var actions: some View {
        HStack(spacing: 10) {
            Button { model.launch(game) } label: {
                HarborLabel(running ? "运行中" : "启动游戏", systemImage: "play.fill")
                    .padding(.horizontal, 9)
            }
            .buttonStyle(HarborButtonStyle(prominent: true))
            .harborControlSize(.regular)
            .disabled(running)
            if running {
                Button { model.stopGame(game) } label: {
                    HarborLabel("关闭游戏", systemImage: "stop.fill")
                }
                .buttonStyle(HarborButtonStyle())
                .harborControlSize(.regular)
            }
            Button { model.inspectedGame = game } label: {
                HarborSymbol(systemName: "slider.horizontal.3")
                    .frame(width: 24, height: 20)
            }
            .buttonStyle(HarborButtonStyle())
            .harborHelp("管理实例")
        }
    }
}
struct ShengganMark:View {
    var body:some View{HarborMonogram(darkInk:false)}
}
struct WorldIcon:View {
    let game:GameInstance
    var body:some View{Group{if let image=InstanceArt.image(game){Image(nsImage:image).resizable().interpolation(.high).scaledToFit()}else{ZStack{RoundedRectangle(cornerRadius:13).fill(Color.primary.opacity(0.035));HarborSymbol(systemName:"cube.transparent").font(.system(size:23,weight:.ultraLight)).foregroundColor(.primary.opacity(0.55))}}}.clipShape(RoundedRectangle(cornerRadius:13))}
}
struct NativeBackdrop:View {
    @ObservedObject var model:LauncherModel
    var body:some View{ZStack{
        HarborWallpaperView(settings:model.preferences.wallpaper,appearance:model.appearance,pauseWhenInactive:true,animationEnabled:model.preferences.wallpaper.kind == .video && !model.preferences.performanceMode)
        if model.appearance == .theme{model.themeColor.opacity(0.24).allowsHitTesting(false)}
    }.edgesIgnoringSafeArea(.all)}
}
private struct DownloadStartedNotice:View {
    @ObservedObject var model:LauncherModel
    var body:some View{HStack(alignment:.top,spacing:14){HarborSymbol(systemName:"arrow.down.circle.fill").font(.system(size:24));VStack(alignment:.leading,spacing:9){Text("已开始下载").font(.system(size:16,weight:.semibold));Text(model.downloadNotice ?? "").font(.system(size:12)).fixedSize(horizontal:false,vertical:true);Button("查看任务"){model.modal=nil;model.inspectedGame=nil;model.section = .downloads;model.downloadCategory="tasks";model.downloadNotice=nil}.buttonStyle(HarborButtonStyle())};Button{model.downloadNotice=nil}label:{HarborSymbol(systemName:"xmark").frame(width:24,height:24)}.buttonStyle(HarborBareButtonStyle())}.padding(20).frame(maxWidth:470).harborGlass(appearance:model.appearance,radius:22).shadow(color:.black.opacity(0.12),radius:18,y:8)}
}

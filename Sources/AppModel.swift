import AppKit
import SwiftUI
import Combine
import Darwin
import Security

@MainActor final class LauncherModel: ObservableObject {
    @Published var preferences: NativePreferences { didSet { if preferences.performanceMode{showIntro=false};persist() } }
    let sakura=SakuraConnection()
    let terracotta=TerracottaConnection()
    @Published var invitedServer=""
    let social=HarborSocial()
    @Published var section: NativeSection = .library
    @Published var games: [GameInstance] = []
    @Published var remote: [RemoteGame] = []
    @Published var accounts: [LauncherAccount] = []
    @Published var skinProfiles:[String:SkinProfile]=[:]
    @Published var skinLoading:Set<String>=[]
    @Published var skinErrors:[String:String]=[:]
    @Published var search = ""
    @Published var downloadCategory="minecraft"
    @Published var works: [WorkItem] = []
    @Published var errorMessage: String?
    @Published var downloadNotice:String? {didSet{
        downloadNoticeTask?.cancel();guard downloadNotice != nil else{return}
        downloadNoticeTask=Task{try? await HarborDelay.sleep(seconds:HarborNoticePolicy.lifetime);guard !Task.isCancelled else{return};downloadNotice=nil}
    }}
    var resourceInstalling:[String:Set<UUID>]=[:]
    @Published var toastMessage: String?
    @Published var inspectedGame: GameInstance?
    @Published var modal: HarborModal?
    @Published var modMetadata: [String:[ModFile]] = [:]
    @Published var resourceRecords:[String:InstanceResourceRecord]=[:]
    @Published var resourceIndexing:Set<String>=[]
    @Published var resourceLookupStatus:[String:String]=[:]
    var resourceIndexed:Set<String>=[]
    let contentChanged=PassthroughSubject<Void,Never>()
    @Published var editingContent=false
    var localizationPaths:Set<String>=[]
    var packImporting=false
    var nativeTasks:[UUID:Task<Void,Never>]=[:]
    @Published var migrating=false
    @Published var migrationStatus=""
    @Published var cachedCatalog = false
    @Published var loadingCatalog = false
    @Published var deviceCode: String?
    @Published var verificationURL: String?
    @Published var showIntro = true
    @Published var running: Set<String> = []
    @Published var logLines: [String] = []
    private var processes: [UUID:Process] = [:]
    var gameControls:[String:URL]=[:]
    private var reconnectedControls: [String: URL] = [:]
    private var reconnectTask: Task<Void, Never>?
    private var launchJobs: [UUID: String] = [:]
    var shortcutWatcher:InstanceShortcutWatcher?
    private var preferenceWork:DispatchWorkItem?
    private let preferenceQueue=DispatchQueue(label:"net.morben.mcharbor.preferences")
    private var toastTask: Task<Void,Never>?
    private var downloadNoticeTask: Task<Void,Never>?
    var selected: GameInstance? { games.first{$0.id==preferences.selectedGame} ?? games.first }
    var selectedAccount: LauncherAccount? { accounts.first{$0.id==preferences.selectedAccount} ?? accounts.first }
    var appearance: HarborAppearance { preferences.appearance }
    var themeColor: Color { let color=Color(hexString:preferences.themeHex);return appearance == .theme ? color.paleThemeColor:color }
    var themeRuntime:HarborThemeRuntime{HarborThemeRuntime(settings:preferences.themeCustomization,appearance:appearance,theme:themeColor)}
    var accentTextColor:Color{themeRuntime.accentText}
    var controlTint:Color{themeRuntime.controlTint}
    var surfaceClarity:Double{HarborSurfacePolicy(clarity:preferences.glassClarity,frosted:preferences.frostedGlass).clarity}
    func displayName(_ game:GameInstance)->String { let alias=(preferences.nickname[game.id] ?? "").trimmingCharacters(in:.whitespacesAndNewlines);return alias.isEmpty ? game.id:alias }
    var filteredGames: [GameInstance] { games.filter{search.isEmpty || ($0.id+" "+$0.version+" "+$0.loader).localizedCaseInsensitiveContains(search)}.sorted { a,b in let af=preferences.favorites.contains(a.id),bf=preferences.favorites.contains(b.id);if af != bf{return af};return a.modified > b.modified } }
    init() {
        NativePaths.prepare()
        let defaults = (try? JSONSerialization.jsonObject(with:JSONEncoder().encode(NativePreferences()))) as? [String:Any] ?? [:]
        let stored = (try? JSONSerialization.jsonObject(with:Data(contentsOf:NativePaths.root.appendingPathComponent("preferences.json")))) as? [String:Any] ?? [:]
        var merged = defaults.merging(stored){ _,saved in saved }
        if let old=stored["glassClarity"] as? Double,old<0{merged["glassClarity"]=0.0;merged["frostedGlass"]=true}
        if let old=merged["glassClarity"] as? Double{merged["glassClarity"]=max(0,min(1,old.isFinite ? old:0.82))}
        preferences = (try? JSONDecoder().decode(NativePreferences.self,from:JSONSerialization.data(withJSONObject:merged))) ?? NativePreferences()
        accounts=(try? JSONDecoder().decode([LauncherAccount].self,from:Data(contentsOf:NativePaths.root.appendingPathComponent("accounts.json")))) ?? []
        for account in accounts{if let profile=SkinStorage.cached(account.id){skinProfiles[account.id]=profile}}
        showIntro=preferences.introEnabled && !preferences.performanceMode && ProcessInfo.processInfo.environment["SHENGGAN_SKIP_INTRO"] != "1"
        ResourceMirror.source=preferences.downloadSource
        HarborAudio.shared.configure(enabled:preferences.soundsEnabled,volume:preferences.soundVolume)
        scan()
        if let bytes=try? Data(contentsOf:NativePaths.root.appendingPathComponent("migration.json")),let receipt=try? JSONDecoder().decode(MigrationReceipt.self,from:bytes){migrationStatus="已接入 \(receipt.instances) 个游戏 · \(accounts.count) 个账号"}
        monitorInstanceShortcuts()
    }
    func persist() {
        ResourceMirror.source=preferences.downloadSource
        HarborAudio.shared.configure(enabled:preferences.soundsEnabled,volume:preferences.soundVolume)
        preferenceWork?.cancel();guard let data=try? JSONEncoder().encode(preferences) else{return}
        let work=DispatchWorkItem{try? data.write(to:NativePaths.root.appendingPathComponent("preferences.json"),options:.atomic)}
        preferenceWork=work;preferenceQueue.asyncAfter(deadline:.now()+0.22,execute:work)
    }
    func flushPreferences(){preferenceWork?.cancel();guard let data=try? JSONEncoder().encode(preferences) else{return};preferenceQueue.sync{try? data.write(to:NativePaths.root.appendingPathComponent("preferences.json"),options:.atomic)}}

    func scan() { let root=preferences.gameRoot;Task { let scanned=await Task.detached(priority:.userInitiated){NativeScanner.scan(root)}.value;games=scanned;refreshRunningGames() } }
    func toast(_ text:String) { toastTask?.cancel();toastMessage=text;toastTask=Task{try? await HarborDelay.sleep(seconds:HarborNoticePolicy.lifetime);if !Task.isCancelled{toastMessage=nil}} }
    func open(_ path:String) { guard FileManager.default.fileExists(atPath:path) else{errorMessage="目录尚不存在。";return};NSWorkspace.shared.open(URL(fileURLWithPath:path)) }
    func selectRoot() { let panel=NSOpenPanel();panel.canChooseDirectories=true;panel.canChooseFiles=false;panel.prompt="选择游戏库";if panel.runModal() == .OK,let url=panel.url{preferences.gameRoot=url.path;scan()} }
    func favorite(_ game:GameInstance) { if preferences.favorites.contains(game.id){preferences.favorites.remove(game.id)}else{preferences.favorites.insert(game.id)} }
    func selectWallpaper() { modal = .wallpapers }
    func fetchCatalog() async {
        guard !loadingCatalog else{return};loadingCatalog=true;defer{loadingCatalog=false}
        let official="https://piston-meta.mojang.com/mc/game/version_manifest_v2.json",mirror="https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json"
        let endpoints=preferences.downloadSource=="official" ? [official,mirror]:[mirror,official]
        let config=URLSessionConfiguration.ephemeral;config.timeoutIntervalForRequest=8;config.timeoutIntervalForResource=15;let session=URLSession(configuration:config);defer{session.invalidateAndCancel()}
        var failures:[String]=[]
        for url in endpoints {
            do {let(data,response)=try await session.data(from:URL(string:url)!);guard (response as? HTTPURLResponse)?.statusCode==200,data.count<8_000_000 else{throw NSError(domain:"下载",code:1,userInfo:[NSLocalizedDescriptionKey:"服务返回无效响应"])};let manifest=try JSONDecoder().decode(VersionManifest.self,from:data);guard !manifest.versions.isEmpty else{throw NSError(domain:"下载",code:2)};remote=manifest.versions;cachedCatalog=false;try? data.write(to:NativePaths.root.appendingPathComponent("versions-cache.json"),options:.atomic);return}
            catch {failures.append(error.localizedDescription)}
        }
        if let data=try? Data(contentsOf:NativePaths.root.appendingPathComponent("versions-cache.json")),let manifest=try? JSONDecoder().decode(VersionManifest.self,from:data) {remote=manifest.versions;cachedCatalog=true}
        else{errorMessage="版本列表暂不可用。\n"+failures.joined(separator:"\n")}
    }
    func install(_ version:RemoteGame,name:String,loader:String,loaderVersion:String) {
        guard !name.isEmpty,!name.contains("/"),!name.contains("\\"),name != ".",name != ".." else{errorMessage="请输入有效的版本名称。";return}
        if games.contains(where:{$0.id==name}){errorMessage="该版本名称已存在。";return}
        backend("install",title:"安装 "+name,arguments:["version":version.id,"name":name,"loader":loader,"loaderVersion":loaderVersion]){_ in self.scan();self.preferences.selectedGame=name;self.toast("安装完成")}
    }
    private func refreshRunningGames() {
        let active = HarborGameReceipts.controls(for: games, in: NativePaths.root)
            .filter { gameControls[$0.key] == nil }
        for id in reconnectedControls.keys where active[id] == nil { running.remove(id) }
        for id in active.keys where !running.contains(id) { running.insert(id) }
        reconnectedControls = active
        guard !active.isEmpty, reconnectTask == nil else { return }
        reconnectTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await HarborDelay.sleep(seconds: 2)
                guard !Task.isCancelled, let self else { return }
                self.refreshRunningGames()
                if self.reconnectedControls.isEmpty {
                    self.reconnectTask = nil
                    return
                }
            }
        }
    }
    func launch(_ game:GameInstance,server:String?=nil) {
        refreshRunningGames()
        guard !running.contains(game.id) else{return}
        guard resourceInstalling[resourceDirectoryKey(game),default:[]].isEmpty else{toast("正在完成此实例的资源安装，请稍后启动");return}
        guard let account=selectedAccount else{inspectedGame=nil;section = .accounts;return}
        var args:[String:Any]=["historySessionID":UUID().uuidString,"id":game.id,"runDirectory":game.runDirectory,"memory":preferences.memory,"gameJava":preferences.javaPath,"accountType":account.kind,"username":account.name,"uuid":account.uuid,"accountID":account.id,"javaExplicit":false,"completeDependencies":preferences.completeDependencies,"loader":game.loader,"version":game.version]
        if let server{args["serverAddress"]=server}
        let options=preferences.instanceOptions[game.id]
        let original=NativeScanner.readJSON(URL(fileURLWithPath:game.directory).appendingPathComponent(".hmcl/config/instance-game-settings.json"))
        if let originalMemory=original["maxMemory"] as? Int,(original["overrideProperties"] as? [String] ?? []).contains("maxMemory"){args["memory"]=originalMemory}
        if let options {if options.memory>0{args["memory"]=options.memory};if !options.javaPath.isEmpty{args["gameJava"]=options.javaPath;args["javaExplicit"]=true};args["jvmArguments"]=options.jvmArguments;args["fullscreen"]=options.fullscreen;args["width"]=options.width;args["height"]=options.height}
        HarborAudio.shared.play(.launch)
        if account.kind != "offline"{guard let privateJSON=KeychainStore.read(account.id),let obj=try? JSONSerialization.jsonObject(with:privateJSON) else{errorMessage="未获得账号凭据。请在系统钥匙串提示中允许访问，或在账号页面重新登录。可在系统弹窗选择“始终允许”，本次运行也会复用已授权的凭据。";return};args["account"]=obj}
        let control=NativePaths.root.appendingPathComponent("launch-control/"+UUID().uuidString+".stop");gameControls[game.id]=control;args["stopFile"]=control.path
        running.insert(game.id)
        backend("launch",title:"启动 "+game.id,arguments:args){_ in self.running.remove(game.id)}
    }
    func repair(_ game:GameInstance) { backend("repair",title:"校验 "+game.id,arguments:["id":game.id,"runDirectory":game.runDirectory]){_ in self.toast("校验完成") } }
    func importPack(){let p=NSOpenPanel();p.allowedFileTypes=["zip","mrpack"];if p.runModal() == .OK,let url=p.url{importPack(url)}}
    func importPack(_ url:URL){
        guard ["zip","mrpack"].contains(url.pathExtension.lowercased()) else{errorMessage="请拖入 ZIP 或 MRPACK 整合包。";return}
        guard !packImporting else{errorMessage="已有整合包正在导入，请等待该任务完成后再导入下一个。";return};packImporting=true
        section = .downloads;downloadCategory="tasks";showIntro=false
        backend("import",title:"导入 "+url.lastPathComponent,arguments:["file":url.path,"name":ResourceInstall.uniqueName(url.deletingPathExtension().lastPathComponent,root:preferences.gameRoot)]){result in self.scan();if let id=result["id"] as? String{self.preferences.selectedGame=id};self.toast("整合包已导入")}
    }
    func stopGame(_ game:GameInstance){
        guard running.contains(game.id),let control=gameControls[game.id] ?? reconnectedControls[game.id] else{errorMessage="此游戏进程不由当前启动器管理，请在游戏内退出。";return}
        let alert=NSAlert();alert.messageText="关闭 "+displayName(game)+"？";alert.informativeText="将请求游戏退出。建议先在游戏内保存并退出存档，避免丢失未保存的进度。";alert.addButton(withTitle:"关闭游戏");alert.addButton(withTitle:"取消")
        guard alert.runModal() == .alertFirstButtonReturn else{return}
        requestGameStop(control)
    }
    private func requestGameStop(_ control: URL) {
        do {
            try FileManager.default.createDirectory(at: control.deletingLastPathComponent(), withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            try Data().write(to: control, options: .atomic)
            toast("已请求停止游戏")
        } catch { errorMessage = error.localizedDescription }
    }
    func backup(_ game:GameInstance) { backend("backup",title:"备份 "+game.id,arguments:["runDirectory":game.runDirectory]){result in self.toast("存档备份完成");if let path=result["path"] as? String{NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath:path)])}} }
    func diagnostics() { backend("diagnostics",title:"检查下载连接",arguments:[:]){result in self.toast("诊断完成");if let report=result["report"] as? String{self.logLines.append(report)}} }
    func addOffline(_ name:String) { guard name.range(of:"^[A-Za-z0-9_]{3,16}$",options:.regularExpression) != nil else{errorMessage="用户名需为 3—16 位英文字母、数字或下划线。";return};let account=LauncherAccount(id:UUID().uuidString,name:name,kind:"offline",uuid:"");accounts.append(account);preferences.selectedAccount=account.id;saveAccounts() }
    func loginMicrosoft() {
        backend("login",title:"Microsoft 登录",arguments:[:]) { result in
            guard let metadata=result["metadata"] as? [String:Any],let name=metadata["name"] as? String,let uuid=metadata["uuid"] as? String else{return}
            let existing=self.accounts.first{$0.kind=="microsoft" && $0.uuid.replacingOccurrences(of:"-",with:"").lowercased()==uuid.replacingOccurrences(of:"-",with:"").lowercased()}
            let id=existing?.id ?? UUID().uuidString
            do {
                try KeychainStore.write(try JSONSerialization.data(withJSONObject:result),id:id)
                let account=LauncherAccount(id:id,name:name,kind:"microsoft",uuid:uuid)
                if let index=self.accounts.firstIndex(where:{$0.id==id}){self.accounts[index]=account}else{self.accounts.append(account)}
                self.preferences.selectedAccount=id;self.saveAccounts();self.deviceCode=nil;self.loadSkin(account,refresh:true);self.toast("登录成功")
            }catch{self.errorMessage=error.localizedDescription}
        }
    }

    func saveExternalAccount(_ result:[String:Any]) throws {
        guard let metadata=result["metadata"] as? [String:Any],let name=metadata["name"] as? String,let uuid=metadata["uuid"] as? String,let raw=result["hmclMetadata"] as? [String:Any],let server=raw["serverBaseURL"] as? String else{throw NSError(domain:"MC Harbor",code:1,userInfo:[NSLocalizedDescriptionKey:"认证服务未返回完整账号信息。"])}
        let existing=accounts.first{account in guard account.kind=="authlibInjector",account.uuid.replacingOccurrences(of:"-",with:"").lowercased()==uuid.replacingOccurrences(of:"-",with:"").lowercased(),let bytes=KeychainStore.read(account.id),let object=(try? JSONSerialization.jsonObject(with:bytes)) as? [String:Any],let prior=object["hmclMetadata"] as? [String:Any] else{return false};return (prior["serverBaseURL"] as? String)==server}
        let id=existing?.id ?? UUID().uuidString
        try KeychainStore.write(try JSONSerialization.data(withJSONObject:result),id:id)
        let account=LauncherAccount(id:id,name:name,kind:"authlibInjector",uuid:uuid)
        if let index=accounts.firstIndex(where:{$0.id==id}){accounts[index]=account}else{accounts.append(account)}
        preferences.selectedAccount=id;saveAccounts();loadSkin(account,refresh:true);toast("外置账号已添加")
    }
    func removeAccount(_ account:LauncherAccount) { accounts.removeAll{$0.id==account.id};KeychainStore.remove(account.id);saveAccounts() }
    func saveAccounts() { if let data=try? JSONEncoder().encode(accounts){try? data.write(to:NativePaths.root.appendingPathComponent("accounts.json"),options:.atomic)} }
    func backend(_ command: String, title: String, arguments: [String: Any], silent: Bool = false,
                 done: @escaping ([String: Any]) -> Void) {
        let job = WorkItem(title: title, detail: "检查启动器 Java；首次使用时可能需要下载。")
        if !silent { works.insert(job, at: 0) }
        var input = arguments
        input["command"] = command
        input["root"] = preferences.gameRoot
        input["source"] = preferences.downloadSource
        input["threads"] = preferences.downloadThreads
        input["clientID"] = preferences.microsoftClientID
        if works.count > 150 {
            works = works.enumerated().filter { $0.offset < 150 || $0.element.active }.map(\.element)
        }

        nativeTasks[job.id] = Task { @MainActor [weak self] in
            guard let self else { return }
            defer { self.nativeTasks.removeValue(forKey: job.id) }
            do {
                let java = try await LightRuntime.shared.executable()
                try Task.checkCancellation()
                let process = try JavaBridge.start(java: java, input: input, event: { [weak self] event in
                    Task { @MainActor in
                        self?.handleBackendEvent(event, job: job, arguments: arguments, silent: silent)
                    }
                }, completion: { [weak self] result in
                    Task { @MainActor in
                        self?.finishBackend(result, command: command, job: job, arguments: arguments, done: done)
                    }
                })
                self.processes[job.id] = process
                if command == "launch", let id = arguments["id"] as? String { self.launchJobs[job.id] = id }
            } catch {
                let error = Task.isCancelled ? CancellationError() : error
                self.finishBackend(.failure(error), command: command, job: job, arguments: arguments, done: done)
            }
        }
    }

    private func handleBackendEvent(_ event: [String: Any], job: WorkItem, arguments: [String: Any], silent: Bool) {
        let kind = event["event"] as? String
        if kind == "accountUpdated", let updated = event["data"], let id = arguments["accountID"] as? String,
           let bytes = try? JSONSerialization.data(withJSONObject: updated) {
            try? KeychainStore.write(bytes, id: id)
        }
        if !silent, let message = event["message"] as? String {
            if logLines.count > 400 { logLines.removeFirst(100) }
            logLines.append(message)
            if let i = works.firstIndex(where: { $0.id == job.id }) { works[i].detail = message }
        }
        if let progress = event["progress"] as? Double, let i = works.firstIndex(where: { $0.id == job.id }) {
            works[i].progress = progress
        }
        if let code = event["deviceCode"] as? String {
            deviceCode = code
            verificationURL = event["url"] as? String
        }
        guard kind == "launched", let id = arguments["id"] as? String else { return }
        running.insert(id)
        if let game = games.first(where: { $0.id == id }) {
            social.begin(game, name: displayName(game), id: arguments["historySessionID"] as? String ?? UUID().uuidString)
        }
        if let i = works.firstIndex(where: { $0.id == job.id }) { works[i].active = false }
        toast("游戏已启动")
        switch preferences.postLaunch {
        case .keep: break
        case .hide: NSApp.hide(nil)
        case .quit:
            flushPreferences()
            NSApp.terminate(nil)
        }
    }

    private func finishBackend(_ result: Result<[String: Any], Error>, command: String, job: WorkItem,
                               arguments: [String: Any], done: ([String: Any]) -> Void) {
        processes.removeValue(forKey: job.id)
        launchJobs.removeValue(forKey: job.id)
        if command == "import" { packImporting = false }
        if command == "migrate" { migrating = false }
        if command == "launch", let id = arguments["id"] as? String {
            running.remove(id)
            social.finish(id)
            if let control = gameControls.removeValue(forKey: id) { try? FileManager.default.removeItem(at: control) }
        }

        let index = works.firstIndex(where: { $0.id == job.id })
        if let index { works[index].active = false }
        switch result {
        case .success(let object):
            if let index { works[index].progress = 1 }
            done(object)
        case .failure(let error) where error is CancellationError:
            if let index { works[index].detail = "已取消" }
        case .failure(let error):
            if let index { works[index].error = true; works[index].detail = error.localizedDescription }
            errorMessage = error.localizedDescription
        }
    }
    func loadMods(_ game:GameInstance,force:Bool=false) {
        if modMetadata[game.id] != nil && !force{return}
        backend("mods",title:"读取模组",arguments:["id":game.id,"runDirectory":game.runDirectory],silent:true){result in
            self.modMetadata[game.id]=(result["mods"] as? [[String:Any]] ?? []).compactMap{m in guard let path=m["path"] as? String else{return nil};return ModFile(id:path.replacingOccurrences(of:".disabled",with:""),name:m["name"] as? String ?? URL(fileURLWithPath:path).lastPathComponent,path:URL(fileURLWithPath:path),enabled:m["enabled"] as? Bool ?? true,size:(m["size"] as? NSNumber)?.int64Value ?? 0,version:m["version"] as? String ?? "",authors:m["authors"] as? String ?? "",modID:m["modId"] as? String ?? "",iconPath:m["iconPath"] as? String,summary:m["description"] as? String ?? "")}
        }
    }
    func cancel(_ work:WorkItem) {
        if let id = launchJobs[work.id], let control = gameControls[id] {
            requestGameStop(control)
        } else {
            processes[work.id]?.terminate()
            nativeTasks[work.id]?.cancel()
        }
    }
}

enum KeychainStore {
    static let service="net.morben.shenggan.accounts.light"
    private static let lock=NSRecursiveLock()
    private static var cache:[String:Data]=[:]
    static var remembersSession:Bool{UserDefaults.standard.object(forKey:"harbor.rememberCredentials") as? Bool ?? true}
    static func clearSession(){lock.lock();defer{lock.unlock()};cache.removeAll()}
    static func write(_ data:Data,id:String)throws {
        lock.lock();defer{lock.unlock()}
        let query=[kSecClass:kSecClassGenericPassword,kSecAttrService:service,kSecAttrAccount:id] as CFDictionary
        let update=SecItemUpdate(query,[kSecValueData:data] as CFDictionary)
        if update==errSecSuccess{if remembersSession{cache[id]=data};return}
        guard update==errSecItemNotFound else{throw NSError(domain:NSOSStatusErrorDomain,code:Int(update))}
        let result=SecItemAdd([kSecClass:kSecClassGenericPassword,kSecAttrService:service,kSecAttrAccount:id,kSecValueData:data,kSecAttrAccessible:kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly] as CFDictionary,nil)
        guard result==errSecSuccess else{throw NSError(domain:NSOSStatusErrorDomain,code:Int(result))};if remembersSession{cache[id]=data}
    }
    static func read(_ id:String)->Data? {
        lock.lock();defer{lock.unlock()};if remembersSession,let saved=cache[id]{return saved}
        var value:CFTypeRef?;let result=SecItemCopyMatching([kSecClass:kSecClassGenericPassword,kSecAttrService:service,kSecAttrAccount:id,kSecReturnData:true,kSecMatchLimit:kSecMatchLimitOne] as CFDictionary,&value)
        guard result==errSecSuccess,let data=value as? Data else{return nil};if remembersSession{cache[id]=data};return data
    }
    static func remove(_ id:String){lock.lock();defer{lock.unlock()};cache.removeValue(forKey:id);SecItemDelete([kSecClass:kSecClassGenericPassword,kSecAttrService:service,kSecAttrAccount:id] as CFDictionary)}
}

enum JavaBridge {
    static func start(java:URL,input:[String:Any],event:@escaping([String:Any])->Void,completion:@escaping(Result<[String:Any],Error>)->Void)throws->Process {
        let resources=NativePaths.resources
        let process=Process();process.executableURL=java
        let fx=resources.appendingPathComponent("javafx").path+"/*"
        process.arguments=["-Xms32m","-Xmx384m","-Dfile.encoding=UTF-8","-Djava.awt.headless=true","-Dshenggan.headless=true","-Dhmcl.dir="+NativePaths.root.path,"-cp",resources.appendingPathComponent("Backend.jar").path+":"+resources.appendingPathComponent("HMCLCore.jar").path+":"+fx,"net.morben.shenggan.NativeBridge"]
        if input["command"] as? String == "launch" {
            process.executableURL = URL(fileURLWithPath: "/usr/bin/nohup")
            process.arguments = [java.path] + (process.arguments ?? [])
        }
        let data = try JSONSerialization.data(withJSONObject: input)
        let stdin = Pipe(), stdout = Pipe()
        process.standardInput = stdin
        process.standardOutput = stdout
        // The Java protocol uses stdout exclusively. Drain discarded stderr in
        // the kernel instead of retaining a pipe and a blocking reader per task.
        process.standardError = FileHandle.nullDevice
        _ = fcntl(stdin.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1)
        let reader = BridgeReader(event: event, completion: completion)
        process.terminationHandler = { process in reader.processEnded(process.terminationStatus) }
        try process.run()
        try? stdout.fileHandleForWriting.close()
        DispatchQueue.global(qos: .userInitiated).async {
            let output = stdout.fileHandleForReading
            defer { try? output.close() }
            var bytes = [UInt8](repeating: 0, count: 65_536)
            while true {
                // A single read forwards short progress events while the game
                // is still running. Foundation's sized read can wait for EOF.
                let count = bytes.withUnsafeMutableBytes {
                    Darwin.read(output.fileDescriptor, $0.baseAddress, $0.count)
                }
                if count > 0 {
                    reader.receive(Data(bytes.prefix(count)))
                } else if count == 0 {
                    reader.outputEnded()
                    return
                } else if errno != EINTR {
                    reader.outputEnded(error: NSError(domain: NSPOSIXErrorDomain, code: Int(errno)))
                    return
                }
            }
        }
        do {
            try stdin.fileHandleForWriting.harborWrite(contentsOf: data + Data([10]))
            try stdin.fileHandleForWriting.close()
        } catch {
            try? stdin.fileHandleForWriting.close()
            if process.isRunning { process.terminate() }
            throw error
        }
        return process
    }
}
final class BridgeReader: @unchecked Sendable {
    private var buffer = Data()
    private var result: [String: Any]?
    private var failure: String?
    private var outputClosed = false
    private var terminationStatus: Int32?
    private var finished = false
    private let lock = NSLock()
    private let event: ([String: Any]) -> Void
    private let completion: (Result<[String: Any], Error>) -> Void

    init(event: @escaping ([String: Any]) -> Void, completion: @escaping (Result<[String: Any], Error>) -> Void) {
        self.event = event
        self.completion = completion
    }

    func receive(_ data: Data) {
        lock.lock()
        buffer.append(data)
        var events: [[String: Any]] = []
        while let index = buffer.firstIndex(of: 10) {
            let line = buffer[..<index]
            buffer.removeSubrange(...index)
            guard let object = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] else { continue }
            switch object["event"] as? String {
            case "result": result = object["data"] as? [String: Any] ?? [:]
            case "error": failure = object["message"] as? String
            default: events.append(object)
            }
        }
        lock.unlock()
        for object in events { event(object) }
    }

    func outputEnded(error: Error? = nil) {
        lock.lock()
        outputClosed = true
        if let error, failure == nil { failure = error.localizedDescription }
        let outcome = takeOutcome()
        lock.unlock()
        if let outcome { completion(outcome) }
    }

    func processEnded(_ code: Int32) {
        lock.lock()
        terminationStatus = code
        let outcome = takeOutcome()
        lock.unlock()
        if let outcome { completion(outcome) }
    }

    private func takeOutcome() -> Result<[String: Any], Error>? {
        guard outputClosed, let code = terminationStatus, !finished else { return nil }
        finished = true
        buffer.removeAll(keepingCapacity: false)
        if code == 0, let result, failure == nil { return .success(result) }
        return .failure(NSError(domain: "MC Harbor", code: Int(code), userInfo: [
            NSLocalizedDescriptionKey: failure ?? "后台任务未完成。请查看下载记录。"
        ]))
    }
}

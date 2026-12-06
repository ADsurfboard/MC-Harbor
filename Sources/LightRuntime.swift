import CryptoKit
import Foundation

actor LightRuntime {
    static let shared = LightRuntime()
    private static let runtimeVersion = "17.0.21.1"
    private struct Archive {
        let architecture: String
        let size: Int
        let sha256: String

        var urls: [URL] {
            let version = "17.0.21.1+5"
            let name = "bellsoft-jre\(version)-macos-\(architecture).tar.gz"
            return [
                URL(string: "https://download.bell-sw.com/java/\(version)/\(name)")!,
                URL(string: "https://github.com/bell-sw/Liberica/releases/download/\(version)/\(name)")!
            ]
        }
    }

    #if arch(arm64)
    private static let archive = Archive(architecture: "aarch64", size: 52_143_996,
        sha256: "5c4733cc90cc6c7d95c37cb0a716f98a1b7fd634c934dd6b6f04b76223f8a6d6")
    private static let acceptedArchitectures = ["aarch64", "arm64"]
    #else
    private static let archive = Archive(architecture: "amd64", size: 53_356_699,
        sha256: "b4ea71c90eb1d02c3e3ec6bfcfb90302c26de633440910b59867341f9e8f1316")
    private static let acceptedArchitectures = ["x86_64", "amd64"]
    #endif

    private var preparing: Task<URL, Error>?
    private var ready: URL?

    private static var directory: URL {
        NativePaths.root.appendingPathComponent("launcher-java", isDirectory: true)
    }
    private static var managedHome: URL {
        directory.appendingPathComponent("liberica-\(runtimeVersion)-\(archive.architecture)", isDirectory: true)
    }

    func executable() async throws -> URL {
        try Task.checkCancellation()
        if let ready, FileManager.default.isExecutableFile(atPath: ready.path) { return ready }
        if let preparing { return try await preparing.value }
        let task = Task.detached(priority: .userInitiated) {
            if let bundled = Self.validatedJava(in: NativePaths.resources.appendingPathComponent("Runtime")) {
                return bundled.executable
            }
            if let managed = Self.validatedJava(in: Self.managedHome) { return managed.executable }
            if let installed = Self.installedJava() { return installed }
            return try await Self.install()
        }
        preparing = task
        defer { preparing = nil }
        let executable = try await task.value
        ready = executable
        return executable
    }

    private static func validatedJava(in home: URL) -> (executable: URL, major: Int)? {
        let executable = home.appendingPathComponent("bin/java")
        guard FileManager.default.isExecutableFile(atPath: executable.path),
              let release = try? String(contentsOf: home.appendingPathComponent("release"), encoding: .utf8) else {
            return nil
        }
        let properties = release.split(whereSeparator: \.isNewline).compactMap { line -> (String, String)? in
            let parts = line.split(separator: "=", maxSplits: 1)
            guard parts.count == 2 else { return nil }
            return (String(parts[0]), parts[1].trimmingCharacters(in: CharacterSet(charactersIn: "\"")))
        }
        let version = properties.first { $0.0 == "JAVA_VERSION" }?.1
        let architecture = properties.first { $0.0 == "OS_ARCH" }?.1
        guard let majorText = version?.prefix(while: \.isNumber), let major = Int(majorText), major >= 17,
              let architecture, acceptedArchitectures.contains(architecture) else { return nil }
        return (executable, major)
    }

    private static func installedJava() -> URL? {
        let library = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library")
        let folders = [URL(fileURLWithPath: "/Library/Java/JavaVirtualMachines"),
                       library.appendingPathComponent("Java/JavaVirtualMachines")]
        return folders.flatMap { folder in
            (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        }
        .compactMap { validatedJava(in: $0.appendingPathComponent("Contents/Home")) }
        .min { $0.major < $1.major }?.executable
    }

    private static func install() async throws -> URL {
        let files = FileManager.default
        try files.createDirectory(at: directory, withIntermediateDirectories: true,
                                  attributes: [.posixPermissions: 0o700])
        let available = try? directory.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
            .volumeAvailableCapacityForImportantUsage
        if let available, available < 250_000_000 {
            throw FileTransactions.error("准备启动器 Java 需要至少 250 MB 可用空间。")
        }

        let staging = directory.appendingPathComponent(".install-" + UUID().uuidString, isDirectory: true)
        try files.createDirectory(at: staging, withIntermediateDirectories: false,
                                  attributes: [.posixPermissions: 0o700])
        defer { try? files.removeItem(at: staging) }
        let localArchive = try await fetchArchive()
        defer { try? files.removeItem(at: localArchive) }

        let extract = Process()
        extract.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
        extract.arguments = ["-xf", localArchive.path, "-C", staging.path]
        extract.standardError = FileHandle.nullDevice
        try extract.run()
        extract.waitUntilExit()
        let home = staging.appendingPathComponent("jre-\(runtimeVersion).jre", isDirectory: true)
        guard extract.terminationStatus == 0, validatedJava(in: home) != nil else {
            throw FileTransactions.error("下载完成，Java 目录校验失败。")
        }
        do {
            try files.moveItem(at: home, to: managedHome)
        } catch {
            if let existing = validatedJava(in: managedHome) { return existing.executable }
            throw error
        }
        return managedHome.appendingPathComponent("bin/java")
    }

    private static func fetchArchive() async throws -> URL {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 24
        config.timeoutIntervalForResource = 180
        let session = URLSession(configuration: config, delegate: DownloadLimit(limit: archive.size), delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        for url in archive.urls {
            do {
                let (file, response) = try await session.harborDownload(from: url)
                do {
                    guard (response as? HTTPURLResponse)?.statusCode == 200,
                          try file.resourceValues(forKeys: [.fileSizeKey]).fileSize == archive.size,
                          try checksum(of: file) == archive.sha256 else {
                        throw FileTransactions.error("Java 安装包校验失败。")
                    }
                    return file
                } catch {
                    try? FileManager.default.removeItem(at: file)
                    throw error
                }
            } catch {
                if Task.isCancelled { throw CancellationError() }
            }
        }
        throw FileTransactions.error("启动器 Java 下载或校验失败。请检查网络后重试，也可以使用本机已安装的同架构 Java 17。")
    }

    private static func checksum(of file: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: file)
        defer { handle.closeFile() }
        var hash = SHA256()
        while let data = try handle.harborRead(upToCount: 1_048_576), !data.isEmpty { hash.update(data: data) }
        return hash.finalize().map { String(format: "%02x", $0) }.joined()
    }

    private final class DownloadLimit: NSObject, URLSessionDownloadDelegate {
        let limit: Int64
        init(limit: Int) { self.limit = Int64(limit) }

        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask,
                        didWriteData bytesWritten: Int64, totalBytesWritten: Int64,
                        totalBytesExpectedToWrite: Int64) {
            if totalBytesWritten > limit || totalBytesExpectedToWrite > limit { downloadTask.cancel() }
        }

        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask,
                        didFinishDownloadingTo location: URL) {}

        func urlSession(_ session: URLSession, task: URLSessionTask,
                        willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                        completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(request.url?.scheme == "https" ? request : nil)
        }
    }
}

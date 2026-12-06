import Foundation

private final class HarborRequestCancellation: @unchecked Sendable {
    private let lock = NSLock()
    private var task: URLSessionTask?
    private var cancelled = false

    func start(_ task: URLSessionTask) {
        lock.lock()
        self.task = task
        let cancel = cancelled
        lock.unlock()
        if cancel { task.cancel() }
        task.resume()
    }

    func cancel() {
        lock.lock()
        cancelled = true
        let current = task
        lock.unlock()
        current?.cancel()
    }
}

extension URLSession {
    /// Own the file before leaving URLSession's completion handler.
    func harborDownload(from url: URL) async throws -> (URL, URLResponse) {
        let cancellation = HarborRequestCancellation()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                let task = downloadTask(with: url) { file, response, error in
                    if let error {
                        continuation.resume(throwing: error)
                        return
                    }
                    guard let file, let response else {
                        continuation.resume(throwing: URLError(.badServerResponse))
                        return
                    }
                    let owned = FileManager.default.temporaryDirectory
                        .appendingPathComponent("MCHarborLight-" + UUID().uuidString)
                    do {
                        try FileManager.default.moveItem(at: file, to: owned)
                        continuation.resume(returning: (owned, response))
                    } catch {
                        continuation.resume(throwing: error)
                    }
                }
                cancellation.start(task)
            }
        } onCancel: {
            cancellation.cancel()
        }
    }
}

/// A bounded response reader using the URLSession delegate API available on Catalina.
/// The session keeps connections pooled for searches, avatars, and translation requests.
final class HarborHTTPReader: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    static let shared = HarborHTTPReader()

    private struct Read {
        let limit: Int
        let continuation: CheckedContinuation<(Data, HTTPURLResponse), Error>
        var response: HTTPURLResponse?
        var bytes = Data()
        var complete = false
    }

    private let lock = NSLock()
    private var reads: [Int: Read] = [:]
    private static let responseTooLarge = NSError(domain: "MC Harbor Light", code: 413,
        userInfo: [NSLocalizedDescriptionKey: "服务返回的文件过大。"])
    private let queue: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 1
        return queue
    }()
    private lazy var session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 25
        config.timeoutIntervalForResource = 60
        config.httpMaximumConnectionsPerHost = 6
        config.httpShouldSetCookies = false
        return URLSession(configuration: config, delegate: self, delegateQueue: queue)
    }()

    func read(_ request: URLRequest, limit: Int) async throws -> (Data, HTTPURLResponse) {
        let cancellation = HarborRequestCancellation()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                lock.lock()
                let task = session.dataTask(with: request)
                reads[task.taskIdentifier] = Read(limit: limit, continuation: continuation)
                lock.unlock()
                cancellation.start(task)
            }
        } onCancel: {
            cancellation.cancel()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping (URLRequest?) -> Void) {
        guard let destination = request.url, let original = task.originalRequest else {
            completionHandler(nil)
            return
        }
        let sameOrigin = destination.scheme == original.url?.scheme &&
            destination.host == original.url?.host && destination.port == original.url?.port
        let hasCredential = original.value(forHTTPHeaderField: "Authorization") != nil
        completionHandler(sameOrigin || (!hasCredential && destination.scheme == "https") ? request : nil)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask,
                    didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        guard let http = response as? HTTPURLResponse else {
            completionHandler(.cancel)
            return
        }
        let identifier = dataTask.taskIdentifier
        lock.lock()
        reads[identifier]?.response = http
        let limit = reads[identifier]?.limit ?? 0
        let tooLarge = (200..<300).contains(http.statusCode) && http.expectedContentLength > limit
        let failed = tooLarge ? reads.removeValue(forKey: identifier) : nil
        lock.unlock()
        failed?.continuation.resume(throwing: Self.responseTooLarge)
        completionHandler(tooLarge ? .cancel : .allow)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        let identifier = dataTask.taskIdentifier
        lock.lock()
        guard let response = reads[identifier]?.response, var read = reads.removeValue(forKey: identifier) else {
            lock.unlock()
            return
        }
        let success = (200..<300).contains(response.statusCode)
        let available = (success ? read.limit : 4096) - read.bytes.count
        if success && data.count > available {
            lock.unlock()
            read.continuation.resume(throwing: Self.responseTooLarge)
            dataTask.cancel()
            return
        }
        read.bytes.append(data.prefix(available))
        read.complete = !success && read.bytes.count == 4096
        reads[identifier] = read
        lock.unlock()
        if read.complete { dataTask.cancel() }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        lock.lock()
        let read = reads.removeValue(forKey: task.taskIdentifier)
        lock.unlock()
        guard let read else { return }
        if let error, !read.complete { read.continuation.resume(throwing: error) }
        else if let response = read.response { read.continuation.resume(returning: (read.bytes, response)) }
        else { read.continuation.resume(throwing: URLError(.badServerResponse)) }
    }
}

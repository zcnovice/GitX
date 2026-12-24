import AppKit
import CryptoKit
import Foundation
import Observation

// MARK: - Semantic Version

struct AppVersion: Comparable, Equatable, Hashable, Sendable, CustomStringConvertible {
    let rawString: String
    let numericComponents: [Int]
    let prereleaseIdentifiers: [String]

    init?(_ string: String) {
        let trimmed = string.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        var cleaned = trimmed
        if cleaned.hasPrefix("v") || cleaned.hasPrefix("V") {
            cleaned.removeFirst()
        }
        guard !cleaned.isEmpty else { return nil }

        // Drop build metadata (+...)
        if let plusIndex = cleaned.firstIndex(of: "+") {
            cleaned = String(cleaned[..<plusIndex])
        }

        let corePart: String
        let prereleasePart: String?
        if let hyphenIndex = cleaned.firstIndex(of: "-") {
            corePart = String(cleaned[..<hyphenIndex])
            let pre = String(cleaned[cleaned.index(after: hyphenIndex)...])
            prereleasePart = pre.isEmpty ? nil : pre
        } else {
            corePart = cleaned
            prereleasePart = nil
        }

        let rawSegments = corePart.split(separator: ".", omittingEmptySubsequences: false)
        guard !rawSegments.isEmpty else { return nil }

        var parsedNumbers: [Int] = []
        for seg in rawSegments {
            guard let num = Int(seg), num >= 0 else { return nil }
            parsedNumbers.append(num)
        }

        self.rawString = trimmed
        self.numericComponents = parsedNumbers
        if let prereleasePart {
            self.prereleaseIdentifiers = prereleasePart.split(separator: ".").map(String.init)
        } else {
            self.prereleaseIdentifiers = []
        }
    }

    var normalizedString: String {
        let core = numericComponents.map(String.init).joined(separator: ".")
        if prereleaseIdentifiers.isEmpty {
            return core
        }
        return "\(core)-\(prereleaseIdentifiers.joined(separator: "."))"
    }

    var description: String { normalizedString }

    static func == (lhs: AppVersion, rhs: AppVersion) -> Bool {
        let maxCount = max(lhs.numericComponents.count, rhs.numericComponents.count)
        for i in 0..<maxCount {
            let l = i < lhs.numericComponents.count ? lhs.numericComponents[i] : 0
            let r = i < rhs.numericComponents.count ? rhs.numericComponents[i] : 0
            if l != r { return false }
        }
        return lhs.prereleaseIdentifiers == rhs.prereleaseIdentifiers
    }

    func hash(into hasher: inout Hasher) {
        var trimmed = numericComponents
        while trimmed.count > 1 && trimmed.last == 0 {
            trimmed.removeLast()
        }
        hasher.combine(trimmed)
        hasher.combine(prereleaseIdentifiers)
    }

    static func < (lhs: AppVersion, rhs: AppVersion) -> Bool {
        let maxCount = max(lhs.numericComponents.count, rhs.numericComponents.count)
        for i in 0..<maxCount {
            let l = i < lhs.numericComponents.count ? lhs.numericComponents[i] : 0
            let r = i < rhs.numericComponents.count ? rhs.numericComponents[i] : 0
            if l != r { return l < r }
        }

        let lPre = lhs.prereleaseIdentifiers
        let rPre = rhs.prereleaseIdentifiers
        if lPre.isEmpty && rPre.isEmpty { return false }
        if lPre.isEmpty { return false } // release > prerelease
        if rPre.isEmpty { return true }  // prerelease < release

        let preCount = max(lPre.count, rPre.count)
        for i in 0..<preCount {
            if i >= lPre.count { return true }
            if i >= rPre.count { return false }
            let lToken = lPre[i]
            let rToken = rPre[i]
            if lToken == rToken { continue }
            switch (Int(lToken), Int(rToken)) {
            case let (lNum?, rNum?):
                return lNum < rNum
            case (_?, nil):
                return true
            case (nil, _?):
                return false
            case (nil, nil):
                return lToken < rToken
            }
        }
        return false
    }
}

// MARK: - GitHub Release Models

struct GitHubAssetDTO: Decodable, Sendable, Equatable {
    let name: String
    let browserDownloadURL: URL
    let size: Int64
    let contentType: String?
    let digest: String?

    enum CodingKeys: String, CodingKey {
        case name
        case browserDownloadURL = "browser_download_url"
        case size
        case contentType = "content_type"
        case digest
    }
}

struct GitHubReleaseDTO: Decodable, Sendable, Equatable {
    let tagName: String
    let name: String?
    let body: String?
    let htmlURL: URL
    let publishedAt: String?
    let draft: Bool?
    let prerelease: Bool?
    let assets: [GitHubAssetDTO]

    enum CodingKeys: String, CodingKey {
        case tagName = "tag_name"
        case name
        case body
        case htmlURL = "html_url"
        case publishedAt = "published_at"
        case draft
        case prerelease
        case assets
    }
}

struct AppReleaseInfo: Equatable, Sendable {
    let tagName: String
    let version: AppVersion
    let title: String
    let notes: String
    let releasePageURL: URL
    let publishedAt: Date?
    let assetName: String
    let downloadURL: URL
    let assetSize: Int64
    let expectedSHA256: String?
    let isDMG: Bool
}

enum InstallTargetDecision: Equatable, Sendable {
    case autoReplace(targetAppURL: URL)
    case manualOpenDMG(reason: String)
}

enum UpdateCheckSource: String, Equatable, Sendable {
    case manifest
    case api
}

enum UpdateCheckOutcome: Equatable, Sendable {
    case release(AppReleaseInfo, etag: String?, source: UpdateCheckSource, rawData: Data)
    case upToDateViaRedirect(version: AppVersion)
}

enum AppUpdateError: LocalizedError, Sendable {
    case noPublishedRelease
    case rateLimited(resetAt: Date?, latestVersionTag: String?)
    case httpError(statusCode: Int, message: String)
    case invalidVersion(String)
    case untrustedDownloadURL(String)
    case noCompatibleAsset
    case checksumMismatch(expected: String, actual: String)
    case stagingFailed(String)
    case installFailed(String)
    case cancelled

    var errorDescription: String? {
        switch self {
        case .noPublishedRelease:
            return L10n.t("暂未在 GitHub Releases 找到已发布的版本。", "No published release found on GitHub Releases.")
        case let .rateLimited(resetAt, latestVersionTag):
            let resetText = resetAt.map { AppUpdateService.formatRateLimitReset($0) }
            switch (latestVersionTag, resetText) {
            case let (tag?, reset?):
                return L10n.t(
                    "发现新版本 \(tag)，但 GitHub API 请求频率已达上限（预计 \(reset) 恢复），请稍后再试或直接前往浏览器下载。",
                    "Found new version \(tag), but GitHub API rate limit reached (resets around \(reset)). Please try again later or download in your browser."
                )
            case let (tag?, nil):
                return L10n.t(
                    "发现新版本 \(tag)，但 GitHub API 请求频率已达上限，请稍后再试或直接前往浏览器下载。",
                    "Found new version \(tag), but GitHub API rate limit reached. Please try again later or download in your browser."
                )
            case let (nil, reset?):
                return L10n.t(
                    "GitHub API 请求频率已达上限（预计 \(reset) 恢复），请稍后再试或直接前往浏览器下载。",
                    "GitHub API rate limit reached (resets around \(reset)). Please try again later or download in your browser."
                )
            case (nil, nil):
                return L10n.t(
                    "GitHub API 请求频率已达上限，请稍后再试或直接前往浏览器下载。",
                    "GitHub API rate limit reached. Please try again later or download in your browser."
                )
            }
        case let .httpError(code, msg):
            return L10n.t("检查更新失败 (HTTP \(code))：\(msg)", "Update check failed (HTTP \(code)): \(msg)")
        case let .invalidVersion(tag):
            return L10n.t("无法解析发布版本号：\(tag)", "Unable to parse release version: \(tag)")
        case let .untrustedDownloadURL(urlString):
            return L10n.t("更新清单包含不受信任的下载地址：\(urlString)", "Update manifest contains an untrusted download URL: \(urlString)")
        case .noCompatibleAsset:
            return L10n.t("最新版本中未找到可用的 macOS 安装包（.dmg / .zip）。", "No compatible macOS installer (.dmg / .zip) was found in the latest release.")
        case let .checksumMismatch(expected, actual):
            return L10n.t(
                "安装包 SHA-256 校验失败，可能已损坏或被篡改。\n预期：\(expected.prefix(12))…\n实际：\(actual.prefix(12))…",
                "SHA-256 verification failed. The downloaded file may be corrupted.\nExpected: \(expected.prefix(12))…\nActual: \(actual.prefix(12))…"
            )
        case let .stagingFailed(reason):
            return L10n.t("解压或准备安装包失败：\(reason)", "Failed to prepare installer: \(reason)")
        case let .installFailed(reason):
            return L10n.t("自动安装失败：\(reason)", "Automatic installation failed: \(reason)")
        case .cancelled:
            return L10n.t("更新已取消", "Update cancelled")
        }
    }
}

// MARK: - AppUpdateService

enum AppUpdateService {
    typealias HTTPDataTransport = @Sendable (URLRequest) async throws -> (Data, HTTPURLResponse)
    typealias RedirectTagProbe = @Sendable (URL, String) async -> String?

    static let repoOwner = "zcnovice"
    static let repoName = "GitX"
    static let expectedBundleIdentifier = "zcnovice.GitX"
    static let latestManifestEndpoint = URL(string: "https://github.com/\(repoOwner)/\(repoName)/releases/latest/download/latest.json")!
    static let latestReleaseEndpoint = URL(string: "https://api.github.com/repos/\(repoOwner)/\(repoName)/releases/latest")!
    static let latestReleaseRedirectURL = URL(string: "https://github.com/\(repoOwner)/\(repoName)/releases/latest")!
    static let releasesPageURL = URL(string: "https://github.com/\(repoOwner)/\(repoName)/releases")!

    static let defaultHTTPTransport: HTTPDataTransport = { request in
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse else {
            throw AppUpdateError.httpError(statusCode: 0, message: L10n.t("无效响应", "Invalid response"))
        }
        return (data, http)
    }

    static let defaultRedirectTagProbe: RedirectTagProbe = { url, userAgent in
        await probeLatestTagViaRedirect(url: url, userAgent: userAgent)
    }

    static func isTrustedDownloadURL(_ url: URL, tagName: String) -> Bool {
        let prefix = "https://github.com/\(repoOwner)/\(repoName)/releases/download/\(tagName)/"
        return url.absoluteString.hasPrefix(prefix)
    }

    static func parseRateLimitReset(_ headerValue: String?) -> Date? {
        guard let raw = headerValue?.trimmingCharacters(in: .whitespacesAndNewlines),
              let seconds = TimeInterval(raw),
              seconds > 0 else {
            return nil
        }
        return Date(timeIntervalSince1970: seconds)
    }

    static func formatRateLimitReset(_ date: Date, calendar: Calendar = .current, now: Date = Date()) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.calendar = calendar
        formatter.timeZone = calendar.timeZone
        if calendar.isDate(date, inSameDayAs: now) {
            formatter.dateFormat = "HH:mm"
        } else {
            formatter.dateFormat = "yyyy-MM-dd HH:mm"
        }
        return formatter.string(from: date)
    }

    static func parseLatestTagFromRedirectURL(_ url: URL?) -> String? {
        guard let url else { return nil }
        let components = url.pathComponents
        guard let tagIndex = components.firstIndex(of: "tag"),
              tagIndex >= 1,
              components[tagIndex - 1] == "releases",
              tagIndex + 1 < components.count else {
            return nil
        }
        let candidate = components[tagIndex + 1].trimmingCharacters(in: .whitespacesAndNewlines)
        guard !candidate.isEmpty, AppVersion(candidate) != nil else {
            return nil
        }
        return candidate
    }

    static func currentAppVersion(bundle: Bundle = .main) -> String {
        if let short = bundle.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String,
           !short.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return short.trimmingCharacters(in: .whitespacesAndNewlines)
        }
        return "0.0.0"
    }

    static func parseSHA256Digest(_ digest: String?) -> String? {
        guard let raw = digest?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty else {
            return nil
        }
        let hexPart: String
        if raw.lowercased().hasPrefix("sha256:") {
            hexPart = String(raw.dropFirst("sha256:".count)).trimmingCharacters(in: .whitespacesAndNewlines)
        } else {
            hexPart = raw
        }
        let lower = hexPart.lowercased()
        guard lower.count == 64,
              lower.allSatisfy({ ($0 >= "0" && $0 <= "9") || ($0 >= "a" && $0 <= "f") }) else {
            return nil
        }
        return lower
    }

    static func selectBestAsset(from assets: [GitHubAssetDTO]) -> GitHubAssetDTO? {
        let ignoredExtensions = [".blockmap", ".sig", ".sha256", ".txt", ".json", ".yml", ".yaml", ".md"]
        let candidates = assets.filter { asset in
            let lower = asset.name.lowercased()
            return !ignoredExtensions.contains { lower.hasSuffix($0) }
        }

        let dmgAssets = candidates.filter { $0.name.lowercased().hasSuffix(".dmg") }
        if !dmgAssets.isEmpty {
            return pickPreferredArchitectureAsset(from: dmgAssets)
        }

        let zipAssets = candidates.filter {
            let lower = $0.name.lowercased()
            return lower.hasSuffix(".zip") && !lower.contains("source")
        }
        if !zipAssets.isEmpty {
            return pickPreferredArchitectureAsset(from: zipAssets)
        }

        return nil
    }

    private static func pickPreferredArchitectureAsset(from assets: [GitHubAssetDTO]) -> GitHubAssetDTO {
        if assets.count == 1 { return assets[0] }

        #if arch(arm64)
        let preferredTokens = ["arm64", "aarch64", "apple-silicon"]
        let otherArchTokens = ["x86_64", "amd64", "intel"]
        #else
        let preferredTokens = ["x86_64", "amd64", "intel"]
        let otherArchTokens = ["arm64", "aarch64", "apple-silicon"]
        #endif

        if let exact = assets.first(where: { asset in
            let lower = asset.name.lowercased()
            return preferredTokens.contains { lower.contains($0) }
        }) {
            return exact
        }

        if let universal = assets.first(where: { asset in
            let lower = asset.name.lowercased()
            return lower.contains("universal") || !otherArchTokens.contains { lower.contains($0) }
        }) {
            return universal
        }

        return assets[0]
    }

    static func parseRelease(data: Data) throws -> AppReleaseInfo {
        let dto = try JSONDecoder().decode(GitHubReleaseDTO.self, from: data)
        if dto.draft == true || dto.prerelease == true {
            throw AppUpdateError.noPublishedRelease
        }
        guard let version = AppVersion(dto.tagName) else {
            throw AppUpdateError.invalidVersion(dto.tagName)
        }
        guard let asset = selectBestAsset(from: dto.assets) else {
            throw AppUpdateError.noCompatibleAsset
        }
        guard isTrustedDownloadURL(asset.browserDownloadURL, tagName: dto.tagName) else {
            throw AppUpdateError.untrustedDownloadURL(asset.browserDownloadURL.absoluteString)
        }

        let title = (dto.name?.trimmingCharacters(in: .whitespacesAndNewlines)).flatMap { $0.isEmpty ? nil : $0 } ?? dto.tagName
        let notes = dto.body?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let publishedAt = dto.publishedAt.flatMap(parseISO8601Date)

        return AppReleaseInfo(
            tagName: dto.tagName,
            version: version,
            title: title,
            notes: notes,
            releasePageURL: dto.htmlURL,
            publishedAt: publishedAt,
            assetName: asset.name,
            downloadURL: asset.browserDownloadURL,
            assetSize: asset.size,
            expectedSHA256: parseSHA256Digest(asset.digest),
            isDMG: asset.name.lowercased().hasSuffix(".dmg")
        )
    }

    private static func parseISO8601Date(_ string: String) -> Date? {
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = fractional.date(from: string) {
            return date
        }
        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return standard.date(from: string)
    }

    static func computeSHA256(of fileURL: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: fileURL)
        defer { try? handle.close() }

        var hasher = SHA256()
        let chunkSize = 64 * 1024
        while true {
            let chunk = try handle.read(upToCount: chunkSize) ?? Data()
            if chunk.isEmpty { break }
            hasher.update(data: chunk)
        }
        let digest = hasher.finalize()
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    static func evaluateInstallTarget(
        currentBundleURL: URL,
        fileManager: FileManager = .default
    ) -> InstallTargetDecision {
        let path = currentBundleURL.path
        if path.contains("/DerivedData/") {
            return .manualOpenDMG(
                reason: L10n.t(
                    "当前正在运行 Xcode 调试构建（DerivedData），为避免影响开发产物，请手动打开安装包更新。",
                    "Running from Xcode DerivedData. To avoid modifying build products, please open the installer manually."
                )
            )
        }

        if currentBundleURL.pathExtension.lowercased() != "app" {
            return .manualOpenDMG(
                reason: L10n.t(
                    "当前运行路径不是标准 .app 应用包，请手动打开安装包更新。",
                    "Current runtime path is not a standard .app bundle. Please open the installer manually."
                )
            )
        }

        if path.hasPrefix("/Volumes/") || path.contains("/AppTranslocation/") {
            let applicationsDir = "/Applications"
            if fileManager.isWritableFile(atPath: applicationsDir) {
                return .autoReplace(targetAppURL: URL(fileURLWithPath: "/Applications/GitX.app"))
            }
            return .manualOpenDMG(
                reason: L10n.t(
                    "当前从只读映像或临时路径运行，且无权写入 /Applications，请手动拖入更新。",
                    "Running from a read-only volume or translocated path without write access to /Applications. Please install manually."
                )
            )
        }

        let parentDir = currentBundleURL.deletingLastPathComponent().path
        if fileManager.isWritableFile(atPath: parentDir) {
            return .autoReplace(targetAppURL: currentBundleURL)
        }

        return .manualOpenDMG(
            reason: L10n.t(
                "当前应用目录（\(parentDir)）没有写入权限，请手动打开安装包覆盖更新。",
                "No write permission for \(parentDir). Please open the installer to update manually."
            )
        )
    }

    // MARK: - Networking

    static func fetchLatestRelease(
        currentVersion: String,
        etag: String?,
        etagSource: UpdateCheckSource? = nil,
        cachedData: Data?,
        transport: HTTPDataTransport = defaultHTTPTransport,
        redirectProbe: RedirectTagProbe = defaultRedirectTagProbe
    ) async throws -> UpdateCheckOutcome {
        let userAgent = "GitX/\(currentVersion)"

        // 1. Primary: static latest.json release asset (bypasses api.github.com IP rate limits)
        var manifestRequest = URLRequest(url: latestManifestEndpoint)
        manifestRequest.httpMethod = "GET"
        manifestRequest.timeoutInterval = 20
        manifestRequest.cachePolicy = .reloadIgnoringLocalCacheData
        manifestRequest.setValue("application/json", forHTTPHeaderField: "Accept")
        manifestRequest.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        if etagSource == .manifest, let etag, !etag.isEmpty, cachedData != nil {
            manifestRequest.setValue(etag, forHTTPHeaderField: "If-None-Match")
        }

        do {
            let (data, http) = try await transport(manifestRequest)
            if http.statusCode == 304, let cachedData {
                let release = try parseRelease(data: cachedData)
                return .release(release, etag: etag, source: .manifest, rawData: cachedData)
            }
            if (200...299).contains(http.statusCode) {
                let release = try parseRelease(data: data)
                let newETag = http.value(forHTTPHeaderField: "ETag")
                return .release(release, etag: newETag, source: .manifest, rawData: data)
            }
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            // Fall through to GitHub REST API for older releases without latest.json or transient manifest failures.
        }

        // 2. Fallback: GitHub REST API (with ETag cache and rate-limit fallback)
        var apiRequest = URLRequest(url: latestReleaseEndpoint)
        apiRequest.httpMethod = "GET"
        apiRequest.timeoutInterval = 20
        apiRequest.cachePolicy = .reloadIgnoringLocalCacheData
        apiRequest.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        apiRequest.setValue("2022-11-28", forHTTPHeaderField: "X-GitHub-Api-Version")
        apiRequest.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        if (etagSource == .api || etagSource == nil), let etag, !etag.isEmpty, cachedData != nil {
            apiRequest.setValue(etag, forHTTPHeaderField: "If-None-Match")
        }

        let (data, http) = try await transport(apiRequest)

        if http.statusCode == 304, let cachedData {
            let release = try parseRelease(data: cachedData)
            return .release(release, etag: etag, source: .api, rawData: cachedData)
        }

        if http.statusCode == 404 {
            throw AppUpdateError.noPublishedRelease
        }

        if http.statusCode == 403 || http.statusCode == 429 {
            let remaining = http.value(forHTTPHeaderField: "X-RateLimit-Remaining")
            if http.statusCode == 429 || remaining == "0" {
                let resetAt = parseRateLimitReset(http.value(forHTTPHeaderField: "X-RateLimit-Reset"))
                let detectedTag = await redirectProbe(latestReleaseRedirectURL, userAgent)
                if let detectedTag,
                   let latestVer = AppVersion(detectedTag),
                   let currentVer = AppVersion(currentVersion),
                   latestVer <= currentVer {
                    return .upToDateViaRedirect(version: latestVer)
                }
                throw AppUpdateError.rateLimited(resetAt: resetAt, latestVersionTag: detectedTag)
            }
        }

        guard (200...299).contains(http.statusCode) else {
            let snippet = String(data: data, encoding: .utf8)?.prefix(200) ?? ""
            throw AppUpdateError.httpError(statusCode: http.statusCode, message: String(snippet))
        }

        let newETag = http.value(forHTTPHeaderField: "ETag")
        let release = try parseRelease(data: data)
        return .release(release, etag: newETag, source: .api, rawData: data)
    }

    private static func probeLatestTagViaRedirect(url: URL, userAgent: String) async -> String? {
        let delegate = NoRedirectSessionDelegate()
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 10
        config.timeoutIntervalForResource = 10
        let session = URLSession(configuration: config, delegate: delegate, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }

        var request = URLRequest(url: url)
        request.httpMethod = "HEAD"
        request.cachePolicy = .reloadIgnoringLocalCacheData
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")

        guard let (_, response) = try? await session.data(for: request),
              let http = response as? HTTPURLResponse else {
            return nil
        }

        if let location = http.value(forHTTPHeaderField: "Location"),
           let target = URL(string: location, relativeTo: url)?.absoluteURL,
           let tag = parseLatestTagFromRedirectURL(target) {
            return tag
        }

        return parseLatestTagFromRedirectURL(http.url)
    }

    static func downloadAsset(
        from url: URL,
        to destinationURL: URL,
        onProgress: @escaping @Sendable (Int64, Int64) -> Void,
        onTaskCreated: @escaping @Sendable (URLSessionDownloadTask) -> Void
    ) async throws -> URL {
        let delegate = UpdateDownloadSessionDelegate(
            destinationURL: destinationURL,
            onProgress: onProgress
        )
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 30
        config.timeoutIntervalForResource = 600
        let session = URLSession(configuration: config, delegate: delegate, delegateQueue: nil)

        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                delegate.installContinuation(continuation, session: session)
                var request = URLRequest(url: url)
                request.setValue("GitX/\(currentAppVersion())", forHTTPHeaderField: "User-Agent")
                let task = session.downloadTask(with: request)
                delegate.attach(task: task)
                onTaskCreated(task)
                task.resume()
            }
        } onCancel: {
            delegate.cancel()
        }
    }

    // MARK: - Pre-quit Staging

    static func stageDownloadedUpdate(
        fileURL: URL,
        isDMG: Bool,
        stagingDir: URL
    ) async throws -> URL {
        try await Task.detached(priority: .userInitiated) {
            let fm = FileManager.default
            let stagedAppURL = stagingDir.appendingPathComponent("GitX.app", isDirectory: true)
            if fm.fileExists(atPath: stagedAppURL.path) {
                try fm.removeItem(at: stagedAppURL)
            }

            if isDMG {
                let mountPoint = try attachDMG(at: fileURL)
                defer {
                    _ = try? runProcess(executable: "/usr/bin/hdiutil", arguments: ["detach", mountPoint, "-force"])
                }
                let mountedURL = URL(fileURLWithPath: mountPoint, isDirectory: true)
                let sourceAppURL = try locateAppBundle(in: mountedURL)
                try copyWithDitto(from: sourceAppURL, to: stagedAppURL)
            } else {
                let extractDir = stagingDir.appendingPathComponent("extracted", isDirectory: true)
                if fm.fileExists(atPath: extractDir.path) {
                    try fm.removeItem(at: extractDir)
                }
                try fm.createDirectory(at: extractDir, withIntermediateDirectories: true)
                let res = try runProcess(
                    executable: "/usr/bin/ditto",
                    arguments: ["-x", "-k", fileURL.path, extractDir.path]
                )
                guard res.status == 0 else {
                    throw AppUpdateError.stagingFailed(res.stderr.isEmpty ? "ditto exited \(res.status)" : res.stderr)
                }
                let sourceAppURL = try locateAppBundle(in: extractDir)
                try copyWithDitto(from: sourceAppURL, to: stagedAppURL)
            }

            // Best-effort quarantine removal on staged bundle
            _ = try? runProcess(executable: "/usr/bin/xattr", arguments: ["-cr", stagedAppURL.path])

            return stagedAppURL
        }.value
    }

    private static func attachDMG(at dmgURL: URL) throws -> String {
        let res = try runProcess(
            executable: "/usr/bin/hdiutil",
            arguments: ["attach", dmgURL.path, "-nobrowse", "-readonly", "-plist"]
        )
        guard res.status == 0, let plistData = res.stdout.data(using: .utf8) else {
            throw AppUpdateError.stagingFailed(res.stderr.isEmpty ? "hdiutil attach failed (\(res.status))" : res.stderr)
        }
        guard let plist = try PropertyListSerialization.propertyList(from: plistData, options: [], format: nil) as? [String: Any],
              let entities = plist["system-entities"] as? [[String: Any]] else {
            throw AppUpdateError.stagingFailed(L10n.t("无法解析 DMG 挂载信息", "Unable to parse DMG mount metadata"))
        }
        if let mountPoint = entities.compactMap({ $0["mount-point"] as? String }).first(where: { !$0.isEmpty }) {
            return mountPoint
        }
        throw AppUpdateError.stagingFailed(L10n.t("未找到 DMG 挂载点", "DMG mount point not found"))
    }

    private static func locateAppBundle(in directory: URL) throws -> URL {
        let fm = FileManager.default
        let contents = try fm.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.isDirectoryKey],
            options: [.skipsHiddenFiles]
        )
        let apps = contents.filter { $0.pathExtension.lowercased() == "app" }

        if let exact = apps.first(where: { $0.lastPathComponent == "GitX.app" }) {
            guard matchesExpectedBundleID(appURL: exact) else {
                throw AppUpdateError.stagingFailed(L10n.t("安装包 Bundle ID 不匹配", "Installer Bundle ID mismatch"))
            }
            return exact
        }

        if let matching = apps.first(where: { matchesExpectedBundleID(appURL: $0) }) {
            return matching
        }

        throw AppUpdateError.stagingFailed(L10n.t("安装包内未找到有效的 GitX.app", "Valid GitX.app not found in installer"))
    }

    private static func matchesExpectedBundleID(appURL: URL) -> Bool {
        let infoPlistURL = appURL.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: infoPlistURL),
              let plist = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil) as? [String: Any],
              let bundleID = plist["CFBundleIdentifier"] as? String else {
            return false
        }
        return bundleID == expectedBundleIdentifier
    }

    private static func copyWithDitto(from source: URL, to destination: URL) throws {
        let res = try runProcess(executable: "/usr/bin/ditto", arguments: [source.path, destination.path])
        guard res.status == 0 else {
            throw AppUpdateError.stagingFailed(res.stderr.isEmpty ? "ditto copy failed (\(res.status))" : res.stderr)
        }
    }

    // MARK: - Atomic Swap & Relaunch

    static func swapScript(
        stagedAppURL: URL,
        targetAppURL: URL,
        stagingDir: URL,
        pid: Int32
    ) -> String {
        let targetParent = targetAppURL.deletingLastPathComponent()
        let backupAppURL = targetParent.appendingPathComponent(".GitX-update-backup-\(UUID().uuidString).app", isDirectory: true)

        let sameVolume = areOnSameVolume(stagedAppURL, targetParent)
        let qStaged = shellQuote(stagedAppURL.path)
        let qTarget = shellQuote(targetAppURL.path)
        let qBackup = shellQuote(backupAppURL.path)
        let qStagingDir = shellQuote(stagingDir.path)

        let installCommand = sameVolume
            ? "mv \(qStaged) \(qTarget)"
            : "/usr/bin/ditto \(qStaged) \(qTarget)"

        return """
        #!/bin/bash
        APP_PID=\(pid)
        TARGET_APP=\(qTarget)
        BACKUP_APP=\(qBackup)
        STAGED_APP=\(qStaged)
        STAGING_DIR=\(qStagingDir)

        # Wait up to 15 seconds for current GitX process to exit
        for _ in $(seq 1 60); do
            if ! kill -0 "$APP_PID" 2>/dev/null; then
                break
            fi
            sleep 0.25
        done

        # Never replace a running app, even when AppKit cancels termination.
        if kill -0 "$APP_PID" 2>/dev/null; then
            exit 75
        fi

        # Backup existing app if present
        HAD_BACKUP=0
        if [ -e "$TARGET_APP" ]; then
            if ! mv "$TARGET_APP" "$BACKUP_APP"; then
                /usr/bin/open "$TARGET_APP" 2>/dev/null || true
                exit 1
            fi
            HAD_BACKUP=1
        fi

        # Install staged app
        if \(installCommand); then
            /usr/bin/xattr -cr "$TARGET_APP" 2>/dev/null || true
            if [ "$HAD_BACKUP" -eq 1 ]; then
                rm -rf "$BACKUP_APP" 2>/dev/null || true
            fi
            /usr/bin/open "$TARGET_APP"
            rm -rf "$STAGING_DIR" 2>/dev/null || true
            exit 0
        else
            rm -rf "$TARGET_APP" 2>/dev/null || true
            if [ "$HAD_BACKUP" -eq 1 ] && [ -e "$BACKUP_APP" ]; then
                mv "$BACKUP_APP" "$TARGET_APP" 2>/dev/null || true
            fi
            /usr/bin/open "$TARGET_APP" 2>/dev/null || true
            exit 1
        fi
        """
    }

    static func launchSwapScript(
        stagedAppURL: URL,
        targetAppURL: URL,
        stagingDir: URL,
        onFailure: @escaping @MainActor @Sendable () -> Void
    ) throws {
        let scriptURL = stagingDir.appendingPathComponent("apply_update.sh")
        let script = swapScript(
            stagedAppURL: stagedAppURL, targetAppURL: targetAppURL,
            stagingDir: stagingDir, pid: ProcessInfo.processInfo.processIdentifier
        )
        try script.write(to: scriptURL, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: scriptURL.path)

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/bash")
        process.arguments = [scriptURL.path]
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        process.qualityOfService = .userInitiated
        process.terminationHandler = { helper in
            // On success the parent is already gone. Only a surviving app can retry.
            if helper.terminationStatus != 0 {
                Task { @MainActor in onFailure() }
            }
        }

        do {
            try process.run()
        } catch {
            throw AppUpdateError.installFailed(error.localizedDescription)
        }
    }

    private static func areOnSameVolume(_ a: URL, _ b: URL) -> Bool {
        let aVol = try? a.resourceValues(forKeys: [.volumeIdentifierKey]).volumeIdentifier as? NSObject
        let bVol = try? b.resourceValues(forKeys: [.volumeIdentifierKey]).volumeIdentifier as? NSObject
        guard let aVol, let bVol else { return false }
        return aVol.isEqual(bVol)
    }

    private static func shellQuote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    private static func runProcess(
        executable: String,
        arguments: [String]
    ) throws -> (status: Int32, stdout: String, stderr: String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments

        let stdoutPipe = Pipe()
        let stderrPipe = Pipe()
        process.standardOutput = stdoutPipe
        process.standardError = stderrPipe

        try process.run()
        process.waitUntilExit()

        let outData = stdoutPipe.fileHandleForReading.readDataToEndOfFile()
        let errData = stderrPipe.fileHandleForReading.readDataToEndOfFile()
        return (
            status: process.terminationStatus,
            stdout: String(data: outData, encoding: .utf8) ?? "",
            stderr: String(data: errData, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        )
    }
}

private final class NoRedirectSessionDelegate: NSObject, URLSessionTaskDelegate, Sendable {
    func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping (URLRequest?) -> Void
    ) {
        completionHandler(nil)
    }
}

// MARK: - Streaming Download Delegate

private final class UpdateDownloadSessionDelegate: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private let destinationURL: URL
    private let onProgress: @Sendable (Int64, Int64) -> Void
    private let lock = NSLock()
    private var continuation: CheckedContinuation<URL, Error>?
    private var session: URLSession?
    private var task: URLSessionDownloadTask?
    private var didFinish = false
    private var lastReportedTime: CFAbsoluteTime = 0
    private var savedURL: URL?
    private var saveError: Error?

    init(
        destinationURL: URL,
        onProgress: @escaping @Sendable (Int64, Int64) -> Void
    ) {
        self.destinationURL = destinationURL
        self.onProgress = onProgress
    }

    func installContinuation(_ continuation: CheckedContinuation<URL, Error>, session: URLSession) {
        lock.lock()
        self.continuation = continuation
        self.session = session
        lock.unlock()
    }

    func attach(task: URLSessionDownloadTask) {
        lock.lock()
        self.task = task
        lock.unlock()
    }

    func cancel() {
        lock.lock()
        let activeTask = task
        lock.unlock()
        activeTask?.cancel()
    }

    private func complete(with result: Result<URL, Error>) {
        lock.lock()
        guard !didFinish else {
            lock.unlock()
            return
        }
        didFinish = true
        let cont = continuation
        let sess = session
        continuation = nil
        session = nil
        task = nil
        lock.unlock()

        sess?.finishTasksAndInvalidate()
        cont?.resume(with: result)
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didWriteData bytesWritten: Int64,
        totalBytesWritten: Int64,
        totalBytesExpectedToWrite: Int64
    ) {
        let now = CFAbsoluteTimeGetCurrent()
        lock.lock()
        let shouldReport = (now - lastReportedTime) >= 0.08 || (totalBytesExpectedToWrite > 0 && totalBytesWritten >= totalBytesExpectedToWrite)
        if shouldReport {
            lastReportedTime = now
        }
        lock.unlock()

        if shouldReport {
            onProgress(totalBytesWritten, totalBytesExpectedToWrite)
        }
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didFinishDownloadingTo location: URL
    ) {
        // Must synchronously move the file before returning, as URLSession deletes `location` afterward.
        do {
            let fm = FileManager.default
            let parent = destinationURL.deletingLastPathComponent()
            if !fm.fileExists(atPath: parent.path) {
                try fm.createDirectory(at: parent, withIntermediateDirectories: true)
            }
            if fm.fileExists(atPath: destinationURL.path) {
                try fm.removeItem(at: destinationURL)
            }
            try fm.moveItem(at: location, to: destinationURL)
            lock.lock()
            savedURL = destinationURL
            lock.unlock()
        } catch {
            lock.lock()
            saveError = error
            lock.unlock()
        }
    }

    func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        didCompleteWithError error: Error?
    ) {
        if let http = task.response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
            complete(with: .failure(AppUpdateError.httpError(
                statusCode: http.statusCode,
                message: HTTPURLResponse.localizedString(forStatusCode: http.statusCode)
            )))
            return
        }

        if let error = error as? URLError, error.code == .cancelled {
            complete(with: .failure(AppUpdateError.cancelled))
            return
        }

        if let error {
            complete(with: .failure(error))
            return
        }

        lock.lock()
        let localError = saveError
        let localURL = savedURL
        lock.unlock()

        if let localError {
            complete(with: .failure(localError))
        } else if let localURL {
            complete(with: .success(localURL))
        } else {
            complete(with: .failure(AppUpdateError.stagingFailed(L10n.t("下载文件缺失", "Downloaded file missing"))))
        }
    }
}

// MARK: - AppUpdater Observable State

enum UpdatePhase: Equatable, Sendable {
    case idle
    case checking
    case upToDate(currentVersion: String)
    case available(AppReleaseInfo)
    case downloading(release: AppReleaseInfo, bytesWritten: Int64, totalBytes: Int64)
    case verifying(release: AppReleaseInfo)
    case staging(release: AppReleaseInfo)
    case readyToInstall(
        release: AppReleaseInfo,
        stagedAppURL: URL?,
        downloadedFileURL: URL,
        targetAppURL: URL?,
        manualReason: String?
    )
    case installing(release: AppReleaseInfo)
    case failed(message: String, release: AppReleaseInfo?)
}

@Observable
@MainActor
final class AppUpdater {
    var phase: UpdatePhase = .idle
    var availableUpdate: AppReleaseInfo?
    var lastCheckedAt: Date?
    var showUpdateSheet: Bool = false

    private let etagKey = "GitX.Updater.ETag"
    private let etagSourceKey = "GitX.Updater.ETagSource"
    private let cachedReleaseKey = "GitX.Updater.CachedRelease"
    private var activeTask: Task<Void, Never>?
    private var activeStagingDir: URL?
    private var pendingRestart: (() -> Void)?

    var isBusy: Bool {
        switch phase {
        case .checking, .downloading, .verifying, .staging, .installing:
            return true
        case .idle, .upToDate, .available, .readyToInstall, .failed:
            return false
        }
    }

    var currentVersionString: String {
        AppUpdateService.currentAppVersion()
    }

    func checkForUpdates(manual: Bool, skippedVersion: String?) async {
        // If already downloading/staging/ready, bring up the sheet when triggered manually
        switch phase {
        case .downloading, .verifying, .staging, .readyToInstall, .installing:
            if manual { showUpdateSheet = true }
            return
        case .checking:
            if manual { showUpdateSheet = true }
            return
        case .idle, .upToDate, .available, .failed:
            break
        }

        if manual {
            phase = .checking
        }

        let currentString = AppUpdateService.currentAppVersion()
        let currentVersion = AppVersion(currentString) ?? AppVersion("0.0.0")!
        let storedETag = UserDefaults.standard.string(forKey: etagKey)
        let storedSource = UserDefaults.standard.string(forKey: etagSourceKey).flatMap(UpdateCheckSource.init(rawValue:))
        let storedData = UserDefaults.standard.data(forKey: cachedReleaseKey)

        do {
            let outcome = try await AppUpdateService.fetchLatestRelease(
                currentVersion: currentString,
                etag: storedETag,
                etagSource: storedSource,
                cachedData: storedData
            )
            lastCheckedAt = Date()

            switch outcome {
            case let .release(release, newETag, source, rawData):
                if let newETag {
                    UserDefaults.standard.set(newETag, forKey: etagKey)
                } else {
                    UserDefaults.standard.removeObject(forKey: etagKey)
                }
                UserDefaults.standard.set(source.rawValue, forKey: etagSourceKey)
                UserDefaults.standard.set(rawData, forKey: cachedReleaseKey)

                if release.version > currentVersion {
                    availableUpdate = release
                    phase = .available(release)
                    let isSkipped = (skippedVersion == release.version.normalizedString)
                    if manual || !isSkipped {
                        showUpdateSheet = true
                    }
                } else {
                    availableUpdate = nil
                    if manual {
                        phase = .upToDate(currentVersion: currentVersion.normalizedString)
                    } else {
                        phase = .idle
                    }
                }

            case .upToDateViaRedirect:
                availableUpdate = nil
                if manual {
                    phase = .upToDate(currentVersion: currentVersion.normalizedString)
                } else {
                    phase = .idle
                }
            }
        } catch {
            if manual {
                phase = .failed(message: error.localizedDescription, release: availableUpdate)
            }
        }
    }

    func startDownloadAndStage(for release: AppReleaseInfo) {
        activeTask?.cancel()
        cleanupStagingDir()

        let stagingDir = URL(fileURLWithPath: NSTemporaryDirectory(), isDirectory: true)
            .appendingPathComponent("GitX-Update-\(UUID().uuidString)", isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: stagingDir, withIntermediateDirectories: true)
        } catch {
            phase = .failed(message: error.localizedDescription, release: release)
            return
        }
        activeStagingDir = stagingDir

        let destinationURL = stagingDir.appendingPathComponent(release.assetName)
        phase = .downloading(release: release, bytesWritten: 0, totalBytes: release.assetSize)

        activeTask = Task { [weak self] in
            guard let self else { return }
            do {
                let downloadedURL = try await AppUpdateService.downloadAsset(
                    from: release.downloadURL,
                    to: destinationURL,
                    onProgress: { [weak self] written, expected in
                        Task { @MainActor [weak self] in
                            guard let self else { return }
                            if case .downloading = self.phase {
                                let effectiveTotal = expected > 0 ? expected : release.assetSize
                                self.phase = .downloading(
                                    release: release,
                                    bytesWritten: written,
                                    totalBytes: effectiveTotal
                                )
                            }
                        }
                    },
                    onTaskCreated: { _ in }
                )

                try Task.checkCancellation()

                if let expectedHash = release.expectedSHA256 {
                    self.phase = .verifying(release: release)
                    let actualHash = try await Task.detached(priority: .userInitiated) {
                        try AppUpdateService.computeSHA256(of: downloadedURL)
                    }.value
                    if actualHash != expectedHash {
                        throw AppUpdateError.checksumMismatch(expected: expectedHash, actual: actualHash)
                    }
                }

                try Task.checkCancellation()

                let decision = AppUpdateService.evaluateInstallTarget(currentBundleURL: Bundle.main.bundleURL)
                switch decision {
                case let .autoReplace(targetAppURL):
                    self.phase = .staging(release: release)
                    let stagedAppURL = try await AppUpdateService.stageDownloadedUpdate(
                        fileURL: downloadedURL,
                        isDMG: release.isDMG,
                        stagingDir: stagingDir
                    )
                    try Task.checkCancellation()
                    self.phase = .readyToInstall(
                        release: release,
                        stagedAppURL: stagedAppURL,
                        downloadedFileURL: downloadedURL,
                        targetAppURL: targetAppURL,
                        manualReason: nil
                    )

                case let .manualOpenDMG(reason):
                    self.phase = .readyToInstall(
                        release: release,
                        stagedAppURL: nil,
                        downloadedFileURL: downloadedURL,
                        targetAppURL: nil,
                        manualReason: reason
                    )
                }
            } catch is CancellationError {
                self.cleanupStagingDir()
                self.phase = .available(release)
            } catch AppUpdateError.cancelled {
                self.cleanupStagingDir()
                self.phase = .available(release)
            } catch {
                self.cleanupStagingDir()
                self.phase = .failed(message: error.localizedDescription, release: release)
            }
        }
    }

    func cancelDownload() {
        activeTask?.cancel()
        activeTask = nil
        cleanupStagingDir()
        if let update = availableUpdate {
            phase = .available(update)
        } else {
            phase = .idle
        }
    }

    func installPreparedUpdate() {
        guard case let .readyToInstall(release, stagedAppURL, downloadedFileURL, targetAppURL, _) = phase else {
            return
        }

        guard let stagedAppURL, let targetAppURL, let stagingDir = activeStagingDir else {
            openDownloadedInstaller()
            return
        }

        dismissForRestart(release: release) { [weak self] in
            guard let self else { return }
            do {
                try AppUpdateService.launchSwapScript(
                    stagedAppURL: stagedAppURL, targetAppURL: targetAppURL, stagingDir: stagingDir
                ) { [weak self] in
                    guard let self, case .installing = self.phase else { return }
                    self.activeStagingDir = stagingDir
                    self.phase = .readyToInstall(
                        release: release, stagedAppURL: stagedAppURL, downloadedFileURL: downloadedFileURL,
                        targetAppURL: targetAppURL,
                        manualReason: L10n.t(
                            "GitX 未能退出，更新已暂停。请关闭其他弹窗后重试。",
                            "GitX could not quit. Close other dialogs and retry the update."
                        )
                    )
                    self.showUpdateSheet = true
                }
                self.activeStagingDir = nil
                NSApp?.terminate(nil)
            } catch {
                self.phase = .readyToInstall(
                    release: release, stagedAppURL: nil, downloadedFileURL: downloadedFileURL,
                    targetAppURL: nil, manualReason: error.localizedDescription
                )
                self.showUpdateSheet = true
            }
        }
    }

    // AppKit refuses termination while the SwiftUI sheet is still attached.
    func dismissForRestart(release: AppReleaseInfo, action: @escaping () -> Void) {
        guard case .readyToInstall = phase else { return }
        phase = .installing(release: release)
        pendingRestart = action
        showUpdateSheet = false
    }

    func updateSheetDidDismiss() {
        let restart = pendingRestart
        pendingRestart = nil
        guard case .installing = phase else { return }
        restart?()
    }

    func openDownloadedInstaller() {
        guard case let .readyToInstall(_, _, downloadedFileURL, _, _) = phase else { return }
        if !NSWorkspace.shared.open(downloadedFileURL) {
            NSWorkspace.shared.activateFileViewerSelecting([downloadedFileURL])
        }
    }

    func openReleasesPage() {
        let url = availableUpdate?.releasePageURL ?? AppUpdateService.releasesPageURL
        NSWorkspace.shared.open(url)
    }

    func clearBadgeAfterSkipping() {
        availableUpdate = nil
        phase = .idle
        showUpdateSheet = false
    }

    private func cleanupStagingDir() {
        guard let dir = activeStagingDir else { return }
        activeStagingDir = nil
        try? FileManager.default.removeItem(at: dir)
    }
}

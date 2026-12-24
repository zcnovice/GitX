import Foundation
import Testing
@testable import GitX

struct GitTrackingBranchTests {
    @Test(arguments: [true, false])
    func createsBranchWithSelectedUpstream(checkout: Bool) async throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("GitXTrackingBranch-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        let path = directory.path
        let remoteRef = "refs/remotes/origin/feat/demo"
        _ = try await GitRunner.shared.run(args: ["init", "-b", "main"], in: path)
        _ = try await GitRunner.shared.run(args: ["remote", "add", "origin", "."], in: path)
        _ = try await GitRunner.shared.run(args: ["config", "branch.autoSetupMerge", "false"], in: path)
        try await GitService.writeLocalConfig(at: path, key: "user.name", value: "GitX Tester")
        try await GitService.writeLocalConfig(at: path, key: "user.email", value: "tester@example.com")
        _ = try await GitRunner.shared.run(args: ["commit", "--allow-empty", "-m", "remote tip"], in: path)
        _ = try await GitRunner.shared.run(args: ["update-ref", remoteRef, "HEAD"], in: path)
        _ = try await GitRunner.shared.run(args: ["commit", "--allow-empty", "-m", "local tip"], in: path)

        // A local branch with the same shorthand must not override the selected remote ref.
        _ = try await GitRunner.shared.run(args: ["branch", "origin/feat/demo"], in: path)
        let branches = try await GitService.branches(at: path)
        let remote = try #require(branches.first { $0.isRemote && $0.fullRef == remoteRef })
        let source = BranchCreationSource.remote(remote)
        #expect(source.suggestedName == "feat/demo")

        let name = checkout ? source.suggestedName : "custom/demo"
        try await GitService.createBranch(at: path, name: name, source: source, checkout: checkout)

        let updated = try await GitService.branches(at: path)
        let created = try #require(updated.first { $0.fullRef == "refs/heads/\(name)" })
        let upstream = try await GitRunner.shared.run(
            args: ["for-each-ref", "--format=%(upstream)", created.fullRef], in: path
        )
        #expect(upstream.stdout.trimmingCharacters(in: .whitespacesAndNewlines) == remoteRef)
        #expect(created.lastCommitHash == remote.lastCommitHash)
        #expect(updated.first(where: \.isCurrent)?.name == (checkout ? name : "main"))
    }
}

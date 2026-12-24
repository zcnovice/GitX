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

extension GitTrackingBranchTests {
    private func withRepo(_ test: (String) async throws -> Void) async throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("GitX Branch \(UUID())")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: url) }
        let path = url.path
        for args in [["init", "-b", "main"], ["config", "user.name", "Tester"],
                     ["config", "user.email", "test@example.invalid"], ["config", "commit.gpgsign", "false"],
                     ["commit", "--allow-empty", "-m", "base"]] {
            try await GitRunner.shared.run(args: args, in: path)
        }
        try await test(path)
    }

    @Test func validatesLiteralNamesAndPrefixCollisions() async throws {
        try await withRepo { path in
            try await GitRunner.shared.run(args: ["branch", "feat/demo"], in: path)
            let branches = try await GitService.branches(at: path)
            for name in ["", "main", "feat", "feat/demo/child", "main/sub", "a..b", "a b", "HEAD", "-x", "@{-1}"] {
                await #expect(throws: BranchActionError.self) {
                    try await GitService.validateBranchName(at: path, name: name, branches: branches)
                }
            }
            try await GitService.validateBranchName(at: path, name: "feat/测试", branches: branches)
        }
    }

    @Test func handlesSlashInRemoteNameAndSkipsSymbolicHead() async throws {
        try await withRepo { path in
            for args in [["remote", "add", "origin", "."], ["remote", "add", "team/fork", "."],
                         ["update-ref", "refs/remotes/team/fork/feat/demo", "HEAD"],
                         ["symbolic-ref", "refs/remotes/team/fork/HEAD", "refs/remotes/team/fork/feat/demo"]] {
                try await GitRunner.shared.run(args: args, in: path)
            }
            let branches = try await GitService.branches(at: path)
            #expect(branches.filter(\.isRemote).count == 1)
            let branch = try #require(branches.first { $0.isRemote })
            #expect(branch.remoteName == "team/fork")
            #expect(BranchCreationSource.remote(branch).suggestedName == "feat/demo")
        }
    }

    @MainActor @Test func failedCreationKeepsSheetOpenAndAllowsRetry() async throws {
        try await withRepo { path in
            let store = AppStore(persistence: RepoStorePersistence(baseDirectory: URL(fileURLWithPath: path).appendingPathComponent("config")))
            let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
            model.openCreateBranchSheet()
            let error = await model.createBranch(name: "main", source: .current, checkout: true)
            #expect(error != nil)
            #expect(model.showCreateBranchSheet)
            #expect(!model.isBusy)
            let retry = await model.createBranch(name: "retry", source: .current, checkout: false)
            #expect(retry == nil)
            #expect(model.localBranches.contains { $0.localName == "retry" })
        }
    }
}

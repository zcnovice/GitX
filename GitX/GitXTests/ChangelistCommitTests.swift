import Foundation
import SwiftUI
import Testing
@testable import GitX

struct ChangelistCommitTests {
    private let root = FileManager.default.temporaryDirectory
        .appendingPathComponent("GitX-commit-\(UUID().uuidString)")
    private var path: String { root.appendingPathComponent("repo").path }

    @discardableResult
    private func git(_ args: String...) async throws -> String {
        try await GitRunner.shared.run(args: args, in: path).stdout
    }

    private func write(_ name: String, _ text: String) throws {
        let url = URL(fileURLWithPath: path).appendingPathComponent(name)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try text.write(to: url, atomically: true, encoding: .utf8)
    }

    private func prepare() async throws {
        try write("old", "base")
        try await git("init", "-b", "main")
        try await git("config", "user.name", "Tester")
        try await git("config", "user.email", "test@example.invalid")
        try await git("config", "commit.gpgsign", "false")
        try await git("config", "core.hooksPath", ".git/isolated-hooks")
        try await git("config", "status.renames", "true")
        try await git("add", "old")
        try await git("commit", "-m", "base")
    }

    @Test func reusedAndProtectedRenamePaths() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try await git("mv", "old", "new")
        try write("old", "private")
        let status = try await GitService.workingChanges(at: path)
        let rename = try #require(status.changes.first { $0.oldPath == "old" })
        await #expect(throws: GitError.self) {
            try await GitService.commitSelectedFiles(at: path, files: [rename], message: "rename")
        }
        #expect(try await git("show", "HEAD:old") == "base")
        #expect(try await git("show", ":new") == "base")
        #expect(try String(contentsOfFile: path + "/old", encoding: .utf8) == "private")
        try FileManager.default.removeItem(atPath: path + "/old")
        for protected in ["old", "new"] {
            await #expect(throws: GitError.self) {
                try await GitService.commitSelectedFiles(
                    at: path, files: [rename], message: "rename", protectedPaths: [protected]
                )
            }
        }
        try await GitService.commitSelectedFiles(at: path, files: [rename], message: "rename")
        #expect(try await git("ls-tree", "--name-only", "HEAD") == "new\n")
    }

    @Test func expandedDirectoryAndRememberedProtection() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("dir/[1].txt", "picked")
        let shown = await GitService.workspaceSnapshot(at: path)
        #expect(shown.changes.map(\.path) == ["dir/[1].txt"])
        var lists = RepoChangeListState.initialDefault()
        lists.lists.append(ChangeList(name: "feature", filePaths: ["dir/"]))
        lists = ChangeListReconciler.reconcile(state: lists, currentChanges: shown.changes)
        #expect(lists.lists.last?.filePaths == ["dir/[1].txt"])
        lists.lists.append(ChangeList(name: "private", isExcludedFromCommit: true, filePaths: ["dir/"]))
        let updated = ChangeListReconciler.reconcile(state: lists, currentChanges: shown.changes)
        #expect(updated.lists.last?.filePaths.contains("dir/[1].txt") == true)
        #expect(updated.lists[1].filePaths.isEmpty)
        await #expect(throws: GitError.self) {
            try await GitService.commitSelectedFiles(
                at: path, files: shown.changes, message: "protected", protectedPaths: ["dir/"]
            )
        }
        try write("dir/1.txt", "unseen")
        try await GitService.commitSelectedFiles(
            at: path, files: shown.changes, message: "explicit", expected: shown.summary
        )
        #expect(try await git("diff", "--name-only", "HEAD^", "HEAD") == "dir/[1].txt\n")
        #expect(try await git("status", "--short") == "?? dir/1.txt\n")
    }

    @Test(arguments: ["branch", "head", "restage", "ignored"])
    func staleSelection(_ reason: String) async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("a", "chosen")
        try write("b", "selected")
        if reason == "restage" { try await git("add", "b") }
        let shown = await GitService.workspaceSnapshot(at: path)
        switch reason {
        case "branch": try await git("switch", "-c", "another")
        case "head": try await git("commit", "--allow-empty", "-m", "external")
        case "restage":
            try write("b", "updated")
            try await git("add", "b")
        default: try write(".gitignore", "b\n")
        }
        let before = try await git("status", "--porcelain=v2", "--branch")
        await #expect(throws: GitError.self) {
            try await GitService.commitSelectedFiles(
                at: path, files: shown.changes, message: "outdated", expected: shown.summary
            )
        }
        #expect(try await git("status", "--porcelain=v2", "--branch") == before)
    }

    @Test func partialAddFailureClearsOnlyNewIntents() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("existing", "already pending")
        try await git("add", "-N", "--", "existing")
        try write("a", "chosen")
        try write("b", "ignored")
        try write(".gitignore", "b\n")
        let before = try await git("status", "--porcelain=v2", "--branch")
        // Simulate an ignore rule changing after the status check but before add.
        await #expect(throws: GitError.self) {
            try await GitService.withCommitIntents(at: path, untrackedPaths: ["a", "b"]) {
                Issue.record("Commit must not run if add fails")
            }
        }
        #expect(try await git("status", "--porcelain=v2", "--branch") == before)
    }

    @Test func cleanupPreservesRealStagingAndDeletedFiles() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("a", "real")
        try write("b", "temporary")
        await #expect(throws: GitError.self) {
            try await GitService.withCommitIntents(at: path, untrackedPaths: ["a", "b"]) {
                try await git("add", "--", "a")
                try FileManager.default.removeItem(atPath: path + "/b")
                throw GitError.cancelled
            }
        }
        #expect(try await git("show", ":a") == "real")
        #expect(try await git("status", "--short") == "A  a\n")
    }

    @Test @MainActor func hookFailurePreservesDraftAndSelection() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("chosen", "selected")
        try write("other", "staged")
        try await git("add", "other")
        try write("other", "working")
        try write(".git/isolated-hooks/pre-commit", "#!/bin/sh\necho edited > old\nexit 1\n")
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: path + "/.git/isolated-hooks/pre-commit")
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root.appendingPathComponent("store")))
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        defer { model.stopWatching() }
        await model.refreshStatusAndChanges()
        model.selectOnlyFilesForCommit(["chosen"])
        model.pushAfterCommit = false
        model.commitSummary = "test"
        model.commitBody = "draft"
        await model.submitCommit()
        #expect(model.errorMessage != nil)
        #expect(model.commitSummary == "test" && model.commitBody == "draft")
        #expect(model.selectedCommitPaths == ["chosen"])
        #expect(model.changes.contains { $0.path == "old" })
        #expect(model.changes.contains { $0.path == "chosen" && $0.isUntracked })
        #expect(try await git("show", ":other") == "staged")
        try await git("config", "core.hooksPath", ".git/disabled")
        await model.submitCommit()
        #expect(model.errorMessage == nil)
        #expect(try await git("diff", "--name-only", "HEAD^", "HEAD") == "chosen\n")
    }

    @Test @MainActor func filteredChangelistReviewKeepsDraftAndOnlyIncludesCheckedFiles() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        for name in ["Login.swift", "hidden file", "unchecked", "private"] {
            try write(name, "content")
        }
        try await git("add", "unchecked")
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root.appendingPathComponent("store")))
        store.settings.useChangesTreeView = true
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        defer { model.stopWatching() }
        await model.refreshStatusAndChanges()
        model.createChangeList(name: "private", comment: "", accentIndex: 0, setActive: false,
                               excludeFromCommit: true, initialPaths: ["private"])
        model.selectOnlyFilesForCommit(["Login.swift", "hidden file", "private"])
        model.commitSummary = "login"
        model.commitBody = "keep this draft"
        model.pushAfterCommit = false
        model.fileFilterText = "   "
        #expect(model.filteredCommitReview == nil)
        model.fileFilterText = "  LOGIN  "
        #expect(model.filteredCommitReview?.hiddenPaths == ["hidden file"])
        #expect(model.filteredCommitReview?.files.count == 2)
        await model.submitCommit()
        let first = try #require(model.pendingFilteredCommit)
        #expect(try await git("log", "-1", "--format=%s") == "base\n")
        model.pendingFilteredCommit = nil
        #expect(model.commitSummary == "login" && model.commitBody == "keep this draft")
        #expect(model.fileFilterText == "  LOGIN  ")
        #expect(model.selectedCommitPaths == ["Login.swift", "hidden file"])
        #expect(try await git("diff", "--cached", "--name-only") == "unchecked\n")

        await model.submitCommit()
        let second = try #require(model.pendingFilteredCommit)
        await model.confirmFilteredCommit(first)
        #expect(model.pendingFilteredCommit?.id == second.id)
        await model.confirmFilteredCommit(second)
        #expect(model.pendingFilteredCommit == nil && model.errorMessage == nil)
        #expect(try await git("diff", "--name-only", "HEAD^", "HEAD") == "Login.swift\nhidden file\n")
        #expect(try await git("diff", "--cached", "--name-only") == "unchecked\n")
    }

    @Test @MainActor func filteredStagingChecksIndexAndRejectsStaleConfirmation() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("old", "index version")
        try await git("add", "old")
        try write("old", "unstaged version")
        try write("other", "not staged")
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root.appendingPathComponent("store")))
        store.settings.changesViewMode = .staging
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        defer { model.stopWatching() }
        await model.refreshStatusAndChanges()
        model.fileFilterText = "OLD"
        #expect(model.filteredCommitReview == nil)
        model.fileFilterText = "no matches"
        #expect(model.stagedFiles.isEmpty)
        #expect(model.filteredCommitReview?.hiddenPaths == ["old"])
        model.commitSummary = "stage"
        model.pushAfterCommit = false
        await model.submitCommit()
        let first = try #require(model.pendingFilteredCommit)
        try await git("add", "other")
        await model.confirmFilteredCommit(first)
        #expect(model.errorMessage != nil)
        #expect(model.commitSummary == "stage" && model.pendingFilteredCommit == nil)
        #expect(try await git("log", "-1", "--format=%s") == "base\n")
        #expect(model.filteredCommitReview?.hiddenPaths.count == 2)

        model.fileFilterText = "other"
        await model.submitCommit()
        let second = try #require(model.pendingFilteredCommit)
        #expect(second.hiddenPaths == ["old"])
        await model.confirmFilteredCommit(second)
        #expect(model.errorMessage == nil)
        #expect(try await git("show", "HEAD:old") == "index version")
        #expect(try await git("diff", "--name-only") == "old\n")
    }

    @Test @MainActor func changedSelectionNeedsFreshReviewAndShowAllDoesNotCommit() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("first", "1")
        try write("second", "2")
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root.appendingPathComponent("store")))
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        defer { model.stopWatching() }
        await model.refreshStatusAndChanges()
        model.selectOnlyFilesForCommit(["first"])
        model.fileFilterText = "first"
        #expect(model.filteredCommitReview == nil)
        model.fileFilterText = "missing"
        model.commitSummary = "draft"
        model.pushAfterCommit = false
        await model.submitCommit()
        let review = try #require(model.pendingFilteredCommit)
        model.selectedCommitPaths = ["second"]
        await model.confirmFilteredCommit(review)
        #expect(model.errorMessage != nil && model.pendingFilteredCommit == nil)
        await model.submitCommit()
        #expect(model.pendingFilteredCommit?.hiddenPaths == ["second"])
        model.showAllCommitFiles()
        #expect(model.filteredCommitReview == nil && model.commitSummary == "draft")
        #expect(model.selectedCommitPaths == ["second"])
        #expect(try await git("log", "-1", "--format=%s") == "base\n")
    }

    @Test @MainActor func disablingConfirmationKeepsNoticeAndPersistsAcrossLaunches() async throws {
        defer { try? FileManager.default.removeItem(at: root) }
        try await prepare()
        try write("old", "staged")
        try await git("add", "old")
        let legacy = try JSONDecoder().decode(AppSettings.self, from: Data("{}".utf8))
        #expect(legacy.confirmFilteredCommit)
        let persistence = RepoStorePersistence(baseDirectory: root.appendingPathComponent("store"))
        var settings = AppSettings(changesViewMode: .staging)
        settings.confirmFilteredCommit = false
        persistence.saveSettings(settings)
        let store = AppStore(persistence: persistence)
        #expect(!store.settings.confirmFilteredCommit)
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        defer { model.stopWatching() }
        await model.refreshStatusAndChanges()
        model.fileFilterText = "missing"
        model.commitSummary = "filtered"
        model.pushAfterCommit = false
        #expect(model.filteredCommitReview?.hiddenPaths == ["old"])
        await model.submitCommit()
        #expect(model.pendingFilteredCommit == nil && model.errorMessage == nil)
        #expect(try await git("log", "-1", "--format=%s") == "filtered\n")
    }

    @Test @MainActor func filteredCommitNoticeFitsNarrowPaneAndLongListsScroll() throws {
        defer { try? FileManager.default.removeItem(at: root) }
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root.appendingPathComponent("store")))
        store.settings.changesViewMode = .staging
        let model = RepositoryWorkspaceModel(repository: SavedRepository(name: "Test", path: path), appStore: store)
        model.changes = (0..<100).map { i in
            GitFileChange(path: String(repeating: "long-folder/", count: 8) + "\(i).swift", oldPath: nil,
                          indexKind: .modified, workTreeKind: nil, isStaged: true, isUnstaged: false,
                          isUntracked: false, isConflicted: false)
        }
        model.fileFilterText = "missing"
        let review = try #require(model.filteredCommitReview)
        #expect(review.hiddenPaths.count == 100)
        for language in AppLanguage.allCases {
            for scheme in [ColorScheme.light, .dark] {
                let width = WorkspaceLayoutMetrics.changesLeftMinWidth - 26
                let notice = FilteredCommitNotice(model: model)
                    .environment(\.appLanguage, language)
                    .environment(\.colorScheme, scheme)
                    .frame(width: width)
                    .fixedSize(horizontal: false, vertical: true)
                let size = NSHostingView(rootView: notice).fittingSize
                #expect(size.width == width && size.height > 0 && size.height <= 80)
                let sheet = FilteredCommitSheet(model: model, review: review)
                    .environment(\.appLanguage, language)
                    .environment(\.colorScheme, scheme)
                let sheetSize = NSHostingView(rootView: sheet).fittingSize
                #expect(sheetSize.width == 480 && sheetSize.height <= 450)
            }
        }
    }
}

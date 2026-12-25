import AppKit
import SwiftUI
import Testing
@testable import GitX

@MainActor
struct HistoryPaneTests {
    @Test func restoresSizesAndFocusByRepository() {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: root))
        let repo = SavedRepository(name: "One", path: root.path)
        let model = RepositoryWorkspaceModel(repository: repo, appStore: store)
        let saved = HistoryPaneLayout(focus: .secondOnly, graphFraction: 0.7, fileListWidth: 428)
        model.historyLayout = saved
        let reloaded = RepositoryWorkspaceModel(repository: repo, appStore: store)
        #expect(reloaded.historyLayout == saved)
        #expect(store.loadHistoryLayout(for: UUID()) == HistoryPaneLayout())
        reloaded.historyLayout.fileListWidth = nil
        #expect(store.loadHistoryLayout(for: repo.id).fileListWidth == nil)
        #expect(store.loadHistoryLayout(for: repo.id).graphFraction == 0.7)
    }

    @Test func ignoresInvalidSizesAndCleansUpLayout() {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let persistence = RepoStorePersistence(baseDirectory: root)
        let id = UUID()
        persistence.saveHistoryLayout(.init(focus: .firstOnly, graphFraction: -1, fileListWidth: 9999), for: id)
        #expect(persistence.loadHistoryLayout(for: id) == HistoryPaneLayout(focus: .firstOnly))
        persistence.deleteHistoryLayout(for: id)
        #expect(persistence.loadHistoryLayout(for: id) == HistoryPaneLayout())
    }
}

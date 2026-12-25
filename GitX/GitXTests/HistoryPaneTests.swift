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

    @Test func toolbarBetweenCompactAndRegularInBothLanguages() {
        for title in ["显示远程", "Show Remotes"] {
            func measure(_ size: GlassPillSize) -> CGSize {
                NSHostingView(rootView: GlassFilterTogglePill(
                    title: title, icon: "cloud", isOn: .constant(true), size: size
                ).fixedSize()).fittingSize
            }
            let compact = measure(.compact)
            let medium = measure(.medium)
            let regular = measure(.regular)
            #expect(compact.width < medium.width && medium.width < regular.width)
            #expect(compact.height < medium.height && medium.height < regular.height)
            #expect(medium.height == 30)
        }
    }

    @Test func switchingFocusKeepsScrollDraftAndNestedSplit() async throws {
        let state = FocusFixture()
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 900, height: 700),
                              styleMask: .borderless, backing: .buffered, defer: false)
        let host = NSHostingView(rootView: FixtureView(state: state))
        window.contentView = host
        defer { window.contentView = nil }

        func scrollViews(_ view: NSView) -> [NSScrollView] {
            if let scroll = view as? NSScrollView { return [scroll] }
            return view.subviews.flatMap { scrollViews($0) }
        }

        func settle() async throws {
            host.layoutSubtreeIfNeeded()
            try await Task.sleep(for: .milliseconds(60))
            host.layoutSubtreeIfNeeded()
        }
        try await settle()
        let graph = try #require(scrollViews(host).first { $0.bounds.width > 850 })
        let editor = try #require(scrollViews(host).first { $0.documentView is NSTextView })
        let originalHeight = graph.bounds.height
        #expect(abs(originalHeight - 482) < 1)
        #expect(abs(editor.bounds.width - 460) < 1)
        graph.contentView.scroll(to: NSPoint(x: 0, y: 1088))
        graph.reflectScrolledClipView(graph.contentView)
        state.draft?.wrappedValue = "未应用的冲突草稿"
        try await settle()
        for focus: GlassSplitFocus in [.secondOnly, .both, .firstOnly, .both] {
            state.focus = focus
            try await settle()
            let current = scrollViews(host)
            #expect(current.contains { $0 === graph })
            #expect(current.contains { $0 === editor })
            #expect(state.draft?.wrappedValue == "未应用的冲突草稿")
            #expect(abs(graph.contentView.bounds.minY - 1088) < 1)
            #expect(abs(editor.bounds.width - 460) < 1)
            #expect(abs(graph.bounds.height - (focus == .firstOnly ? 700 : originalHeight)) < 1)
            #expect(abs(editor.bounds.height - (focus == .secondOnly ? 700 : 206)) < 1)
        }
    }
}

@MainActor
private final class FocusFixture: ObservableObject {
    @Published var focus: GlassSplitFocus = .both
    var draft: Binding<String>?
}

private struct FixtureView: View {
    @ObservedObject var state: FocusFixture
    var body: some View {
        GlassSplitView(axis: .vertical, sizing: .proportional(defaultFraction: 0.56),
                       focus: state.focus, preferredSize: .constant(0.7)) {
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(0..<200, id: \.self) { row in
                        Text("Commit \\(row)").frame(maxWidth: .infinity).frame(height: 34)
                    }
                }
            }
        } second: {
            GlassSplitView(axis: .horizontal, sizing: .fixedFirst(defaultSize: 320),
                           preferredSize: .constant(428)) {
                Text("Files")
            } second: {
                DraftEditor(state: state)
            }
        }
        .frame(width: 900, height: 700)
    }
}

private struct DraftEditor: View {
    let state: FocusFixture
    @State private var draft = ""
    var body: some View {
        TextEditor(text: $draft).onAppear { state.draft = $draft }
    }
}

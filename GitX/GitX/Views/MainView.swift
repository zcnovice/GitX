import AppKit
import SwiftUI

struct MainView: View {
    let session: WindowSession
    @Environment(AppStore.self) private var store
    @Environment(\.colorScheme) private var scheme
    @Environment(\.openWindow) private var openWindow
    @Environment(\.appLanguage) private var lang
    @State private var sidebarWidth: CGFloat = 272
    @State private var dragStartWidth: CGFloat?
    @State private var sidebarSplitSpaceId = UUID()
    @State private var overviewScroll = ScrollActivityTracker()
    @State private var statsScroll = ScrollActivityTracker()

    var body: some View {
        @Bindable var bindableStore = store
        @Bindable var bindableSession = session
        @Bindable var bindableUpdater = store.updater

        ZStack {
            AmbientCanvasBackground(accentIndex: activeAccentIndex)

            GeometryReader { windowGeo in
                let totalWidth = max(1, windowGeo.size.width)
                let totalHeight = max(1, windowGeo.size.height)
                let effectiveSidebarWidth: CGFloat = session.isSidebarVisible
                    ? WorkspaceLayoutMetrics.effectiveSidebarWidth(
                        preferredWidth: sidebarWidth,
                        windowWidth: totalWidth
                    )
                    : 0
                let rightPaneWidth = max(0, totalWidth - effectiveSidebarWidth)

                HStack(spacing: 0) {
                    if session.isSidebarVisible {
                        SidebarView()
                            .frame(width: effectiveSidebarWidth, height: totalHeight)
                            .clipped()
                            .transition(.move(edge: .leading).combined(with: .opacity))

                        // Unified glass resize handle with subtle sidebar seam hairline
                        GlassSplitResizeHandle(
                            axis: .horizontal,
                            hitThickness: 10,
                            crossLength: totalHeight,
                            showHairline: true,
                            accentColor: GitXTheme.accentColor(for: activeAccentIndex),
                            coordinateSpaceName: sidebarSplitSpaceId,
                            onDragChanged: { delta in
                                let base = dragStartWidth ?? effectiveSidebarWidth
                                if dragStartWidth == nil {
                                    dragStartWidth = effectiveSidebarWidth
                                }
                                sidebarWidth = min(
                                    WorkspaceLayoutMetrics.sidebarMaxUserWidth,
                                    max(WorkspaceLayoutMetrics.sidebarMinUserWidth, base + delta)
                                )
                            },
                            onDragEnded: {
                                dragStartWidth = nil
                            },
                            onDoubleClick: {
                                withAnimation(.spring(response: 0.24, dampingFraction: 0.86)) {
                                    sidebarWidth = 272
                                }
                            }
                        )
                        .padding(.horizontal, -5)
                        .zIndex(5)
                    }

                    VStack(spacing: 0) {
                        if !session.openTabRepoIds.isEmpty {
                            ActiveRepoTabBar()
                        }

                        ZStack {
                            Group {
                                switch session.selectedDestination {
                                case .dashboard:
                                    GlobalDashboardView(scrollTracker: overviewScroll)
                                case .globalStats:
                                    StatsDashboardView(mode: .global, scrollTracker: statsScroll)
                                case let .repository(id):
                                    if let repo = store.repositories.first(where: { $0.id == id }) {
                                        RepositoryWorkspaceView(model: store.workspaceModel(for: repo))
                                            .id(repo.id)
                                    } else {
                                        GlobalDashboardView(scrollTracker: overviewScroll)
                                    }
                                }
                            }
                            .frame(minWidth: 0, maxWidth: .infinity, minHeight: 0, maxHeight: .infinity)
                            .padding(.top, (!session.isSidebarVisible && session.openTabRepoIds.isEmpty) ? 28 : 0)

                            if !session.isSidebarVisible {
                                VStack {
                                    HStack(spacing: 8) {
                                        GlassCircleIconButton(
                                            symbol: "sidebar.left",
                                            size: 30,
                                            iconSize: 12.5,
                                            useCardSurface: true,
                                            help: lang.t("展开侧边栏 (⌘\\)", "Show Sidebar (⌘\\)")
                                        ) {
                                            withAnimation(.spring(response: 0.26, dampingFraction: 0.86)) {
                                                session.isSidebarVisible = true
                                            }
                                        }
                                        .padding(.leading, 78)
                                        .padding(.top, session.openTabRepoIds.isEmpty ? 9 : -39)

                                        GlassCircleIconButton(
                                            symbol: "gearshape",
                                            size: 30,
                                            iconSize: 12.5,
                                            useCardSurface: true,
                                            help: lang.t("设置 (⌘,)", "Settings (⌘,)")
                                        ) {
                                            openWindow(id: "settings-window")
                                            NSApp.activate(ignoringOtherApps: true)
                                        }
                                        .padding(.top, session.openTabRepoIds.isEmpty ? 9 : -39)

                                        if session.openTabRepoIds.isEmpty {
                                            TitlebarDragZoomArea()
                                                .frame(height: 34)
                                                .frame(maxWidth: .infinity)
                                                .padding(.top, 7)
                                        } else {
                                            Spacer()
                                        }
                                    }
                                    Spacer()
                                }
                                .zIndex(10)
                            }

                            // OfferLoop-style floating glass dock only on global overview / stats views
                            if session.selectedDestination == .dashboard || session.selectedDestination == .globalStats {
                                VStack {
                                    Spacer()
                                    FloatingGlassDock(
                                        selection: $bindableSession.selectedDestination,
                                        scrollTracker: session.selectedDestination == .globalStats ? statsScroll : overviewScroll
                                    ) {
                                        store.addLocalRepositoryPanel()
                                    }
                                    .padding(.bottom, 18)
                                }
                            }
                        }
                        .frame(minWidth: 0, maxWidth: .infinity, minHeight: 0, maxHeight: .infinity)
                    }
                    .frame(width: rightPaneWidth, height: totalHeight)
                    .clipped()
                }
                .frame(width: totalWidth, height: totalHeight, alignment: .leading)
                .coordinateSpace(name: sidebarSplitSpaceId)
            }
            .ignoresSafeArea(edges: .top)

            if let drag = store.activeTabDrag,
               drag.hoveredTargetSessionId == session.id,
               drag.sourceSessionId != session.id {
                let draggedName = store.repositories.first(where: { $0.id == drag.repoId })?.name ?? lang.t("仓库", "Repository")
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .strokeBorder(Color(hex: 0x3B82F6), lineWidth: 2.5)
                    .padding(3)
                    .overlay(alignment: .top) {
                        HStack(spacing: 6) {
                            Image(systemName: "arrow.down.to.line.compact")
                                .font(.system(size: 11, weight: .bold))
                            Text(lang.t("松手将「\(draggedName)」移入此窗口", "Drop to move \"\(draggedName)\" into this window"))
                                .font(.system(size: 12, weight: .semibold))
                        }
                        .foregroundStyle(.white)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 7)
                        .background(Color(hex: 0x3B82F6), in: Capsule(style: .continuous))
                        .shadow(color: Color(hex: 0x3B82F6).opacity(0.35), radius: 10, x: 0, y: 4)
                        .padding(.top, 52)
                    }
                    .allowsHitTesting(false)
                    .transition(.opacity)
                    .zIndex(25)
            }

            if session.showQuickSwitcher {
                QuickSwitcherOverlay()
                    .transition(.opacity.combined(with: .scale(scale: 0.96)))
                    .zIndex(20)
            }

            if session.isPrimary, let toast = store.toast {
                VStack {
                    ToastOverlay(toast: toast)
                        .padding(.top, 16)
                    Spacer()
                }
                .transition(.move(edge: .top).combined(with: .opacity))
                .allowsHitTesting(false)
                .zIndex(30)
            }
        }
        .background(WindowAccessor(sessionId: session.id, store: store))
        .sheet(isPresented: session.isPrimary ? $bindableStore.showCloneSheet : .constant(false)) {
            CloneRepoSheet()
        }
        .sheet(isPresented: session.isPrimary ? $bindableStore.showScanSheet : .constant(false)) {
            ScanReposSheet()
        }
        .sheet(isPresented: session.isPrimary ? $bindableStore.showSourcetreeImportSheet : .constant(false)) {
            SourcetreeImportSheet()
        }
        .sheet(isPresented: session.isPrimary ? $bindableStore.showNewGroupSheet : .constant(false)) {
            NewGroupSheet()
        }
        .sheet(
            isPresented: session.isPrimary ? $bindableUpdater.showUpdateSheet : .constant(false),
            onDismiss: { store.updater.updateSheetDidDismiss() }
        ) {
            UpdateSheet()
        }
        .task {
            if session.isPrimary {
                await store.bootstrap()
            }
        }
        .onDisappear {
            if !session.isPrimary {
                store.unregisterSecondarySession(session.id)
            }
        }
    }

    private var activeAccentIndex: Int {
        if case let .repository(id) = session.selectedDestination,
           let repo = store.repositories.first(where: { $0.id == id }) {
            return repo.accentIndex
        }
        if session.selectedDestination == .globalStats {
            return 3
        }
        return 2
    }
}

private final class WindowAccessorNSView: NSView {
    var onWindowAttached: ((NSWindow) -> Void)?

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window {
            onWindowAttached?(window)
        }
    }
}

private struct WindowAccessor: NSViewRepresentable {
    let sessionId: UUID
    let store: AppStore

    func makeNSView(context: Context) -> WindowAccessorNSView {
        let view = WindowAccessorNSView()
        view.onWindowAttached = { window in
            store.registerWindow(window, for: sessionId)
        }
        DispatchQueue.main.async {
            if let window = view.window {
                store.registerWindow(window, for: sessionId)
            }
        }
        return view
    }

    func updateNSView(_ nsView: WindowAccessorNSView, context: Context) {
        nsView.onWindowAttached = { window in
            store.registerWindow(window, for: sessionId)
        }
        DispatchQueue.main.async {
            if let window = nsView.window {
                store.registerWindow(window, for: sessionId)
            }
        }
    }
}

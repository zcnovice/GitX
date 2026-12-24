import Foundation
import SwiftUI
import Testing
@testable import GitX

@MainActor
struct DashboardHoverTests {
    @Test func restoresStationaryPointerAfterScrolling() {
        let tracker = ScrollActivityTracker()
        let card = DashboardCardHover()
        tracker.setPointer(inside: true, card: card)
        #expect(card.isHovered)
        tracker.setScrolling(true)
        #expect(!card.isHovered)
        tracker.setScrolling(false)
        #expect(card.isHovered)
    }

    @Test func restoresOnlyLastCardAndIgnoresLateExit() {
        let tracker = ScrollActivityTracker()
        let first = DashboardCardHover()
        let last = DashboardCardHover()
        tracker.setPointer(inside: true, card: first)
        tracker.setScrolling(true)
        tracker.setPointer(inside: true, card: last)
        tracker.setPointer(inside: false, card: first)
        #expect(!last.isHovered)
        tracker.setScrolling(false)
        #expect(!first.isHovered)
        #expect(last.isHovered)
        tracker.setScrolling(true)
        tracker.setPointer(inside: false, card: last)
        tracker.setScrolling(false)
        #expect(!last.isHovered)
    }
}

struct HeatmapHoverTests {
    @MainActor @Test func waitsForBothScrollViewsToStop() {
        let tracker = ScrollActivityTracker()
        tracker.setScrolling(true)
        tracker.setScrolling(true, source: .heatmap)
        tracker.setScrolling(false)
        #expect(tracker.isScrolling)
        tracker.setScrolling(false, source: .heatmap)
        #expect(!tracker.isScrolling)
    }

    @Test func hitTestFollowsBothAxesAndRejectsGaps() {
        func hit(_ x: CGFloat, _ y: CGFloat) -> HeatmapCell? {
            HeatmapCell(at: CGPoint(x: x, y: y), cellSize: 11, spacing: 3, weekCount: 2)
        }
        #expect(hit(5, 5)?.weekday == 0)
        #expect(hit(5, 19)?.weekday == 1)
        #expect(hit(19, 19)?.week == 1)
        #expect(hit(11, 3) == nil)
        #expect(hit(3, 13) == nil)
        #expect(hit(28, 0) == nil)
        #expect(hit(-1, 1) == nil)
        #expect(hit(0, 98) == nil)
    }

    @Test func resolvesTheCurrentSnapshotIncludingEmptySlots() throws {
        let cell = try #require(HeatmapCell(at: CGPoint(x: 5, y: 19), cellSize: 13.5, spacing: 3.5, weekCount: 1))
        let day = DailyContribution(id: "today", date: Date(), count: 3, repoBreakdown: [:])
        let week = HeatmapWeek(id: 0, startDate: day.date, days: [nil, day], monthLabel: nil)
        #expect(cell.day(in: [week]) == day)
        #expect(cell.day(in: []) == nil)
        let empty = HeatmapCell(at: .zero, cellSize: 13.5, spacing: 3.5, weekCount: 1)
        #expect(empty?.day(in: [week]) == nil)
    }
}

@MainActor
struct DockSurfaceTests {
    @Test func glassFollowsOnlyTheActivePage() {
        let overview = ScrollActivityTracker()
        let stats = ScrollActivityTracker()
        func surface(_ tracker: ScrollActivityTracker) -> DockSurface {
            DockSurface(scrolling: tracker.isScrolling, reduceTransparency: false)
        }
        #expect(surface(overview) == .glass)
        overview.setScrolling(true)
        #expect(surface(overview) == .lightweight)
        #expect(surface(stats) == .glass)
        overview.setScrolling(false)
        #expect(surface(overview) == .glass)
    }

    @Test func reducedTransparencyStaysOpaque() {
        for scrolling in [true, false] {
            #expect(DockSurface(scrolling: scrolling, reduceTransparency: true) == .opaque)
        }
    }
}

@MainActor
struct GlassCardShadowTests {
    @Test func lightweightShadowIsOptInAndPreservesLayout() {
        #expect(GlassCardModifier().shadowStyle == .standard)
        for style in [GlassCardShadow.standard, .lightweight(), .lightweight(radius: 6)] {
            for padding: CGFloat in [0, 16] {
                let card = Color.blue.frame(width: 100, height: 48)
                    .glassCard(padding: padding, shadowStyle: style)
                let size = NSHostingView(rootView: card).fittingSize
                #expect(size == CGSize(width: 100 + 2 * padding, height: 48 + 2 * padding))
            }
        }
    }
}

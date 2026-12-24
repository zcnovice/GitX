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

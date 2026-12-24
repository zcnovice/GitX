import Observation

@MainActor
@Observable
final class DashboardCardHover {
    fileprivate(set) var isHovered = false
}

/// Track pointer entry/exit even during momentum scrolling. Only the visible
/// hover state changes at the scroll boundaries, never for every passing row.
@MainActor
final class ScrollActivityTracker {
    private(set) var isScrolling = false
    private weak var cardUnderPointer: DashboardCardHover?

    func setScrolling(_ scrolling: Bool) {
        guard isScrolling != scrolling else { return }
        isScrolling = scrolling
        cardUnderPointer?.isHovered = !scrolling
    }

    func setPointer(inside: Bool, card: DashboardCardHover) {
        if inside {
            guard cardUnderPointer !== card else { return }
            if !isScrolling { cardUnderPointer?.isHovered = false }
            cardUnderPointer = card
            if !isScrolling { card.isHovered = true }
        } else if cardUnderPointer === card {
            cardUnderPointer = nil
            if !isScrolling { card.isHovered = false }
        }
    }
}

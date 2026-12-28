import Foundation

/// A one-shot confirmation for the file selection shown in the sheet.
struct FilteredCommitReview: Identifiable {
    let id = UUID()
    let files: [GitFileChange]
    let hiddenPaths: [String]
    let mode: ChangesViewMode
    let branch: String
    let head: String?
    let amend: Bool
    let push: Bool

    func scopeMatches(_ other: Self) -> Bool {
        files == other.files && hiddenPaths == other.hiddenPaths && mode == other.mode
            && branch == other.branch && head == other.head && amend == other.amend && push == other.push
    }
}

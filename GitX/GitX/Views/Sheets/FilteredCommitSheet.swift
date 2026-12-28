import SwiftUI

struct FilteredCommitNotice: View {
    let model: RepositoryWorkspaceModel
    var showFilter = false
    @Environment(\.appLanguage) private var lang

    var body: some View {
        if let review = model.filteredCommitReview {
            let count = review.hiddenPaths.count
            HStack(spacing: 6) {
                Image(systemName: "exclamationmark.triangle.fill")
                    .foregroundStyle(.orange)
                Text(lang.t(
                    "待提交的 \(review.files.count) 个文件中，\(count) 个被筛选隐藏",
                    "Filtered out of view: \(count) of \(review.files.count) to commit"
                ))
                .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                showAll
            }
            .font(.system(size: 11, weight: .medium))
            .padding(.horizontal, 8)
            .padding(.vertical, 6)
            .background(.orange.opacity(0.12), in: RoundedRectangle(cornerRadius: 8))
        } else if showFilter && !model.fileFilterQuery.isEmpty {
            // The quick composer shares the Changes filter but has no search field of its own.
            HStack {
                Label(model.fileFilterText, systemImage: "line.3.horizontal.decrease.circle")
                    .lineLimit(1)
                    .foregroundStyle(.secondary)
                Spacer()
                showAll
            }
            .font(.system(size: 11))
        }
    }

    private var showAll: some View {
        Button(lang.t("查看全部", "Show All")) { model.showAllCommitFiles() }
            .buttonStyle(.link)
            .fixedSize()
    }
}

struct FilteredCommitSheet: View {
    let model: RepositoryWorkspaceModel
    let review: FilteredCommitReview
    @Environment(\.appLanguage) private var lang

    private var actionTitle: String {
        if review.amend {
            return review.push ? lang.t("修补并推送", "Amend & Push") : lang.t("继续修补", "Amend")
        }
        return review.push ? lang.t("提交并推送", "Commit & Push") : lang.t("继续提交", "Commit")
    }

    var body: some View {
        let count = review.hiddenPaths.count
        let total = review.files.count
        GlassSheetContainer(accentIndex: model.repository.accentIndex) {
            HStack(spacing: 12) {
                GlassSheetBadgeIcon(symbol: "exclamationmark.triangle.fill", accentIndex: 0)
                VStack(alignment: .leading, spacing: 4) {
                    Text(lang.t("确认提交范围", "Review Commit Scope"))
                        .font(.system(size: 16, weight: .bold, design: .rounded))
                    Text(lang.t(
                        "本次将提交 \(total) 个文件，其中以下 \(count) 个被筛选隐藏。",
                        "Files to commit: \(total). Hidden by the current filter: \(count)."
                    ))
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                }
                Spacer()
            }
        } content: {
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 8) {
                    ForEach(review.hiddenPaths, id: \.self) { path in
                        Text(verbatim: path)
                            .font(.system(size: 12, design: .monospaced))
                            .textSelection(.enabled)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .glassCard(cornerRadius: 12, padding: 12)
        } footer: {
            HStack(spacing: 10) {
                Button(lang.t("取消", "Cancel")) { model.pendingFilteredCommit = nil }
                    .buttonStyle(GlassSecondaryButtonStyle(size: .regular))
                    .keyboardShortcut(.cancelAction)
                Spacer()
                Button(lang.t("查看全部文件", "Show All Files")) {
                    model.showAllCommitFiles()
                }
                .buttonStyle(GlassSecondaryButtonStyle(size: .regular))
                Button(actionTitle) {
                    Task { await model.confirmFilteredCommit(review) }
                }
                .buttonStyle(GlassPrimaryButtonStyle(accentIndex: model.repository.accentIndex, size: .regular))
                .disabled(model.isBusy)
            }
        }
        .frame(width: 480, height: min(450, 225 + CGFloat(count) * 24))
    }
}

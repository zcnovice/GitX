import AppKit
import SwiftUI
import Testing
@testable import GitX

@MainActor
struct AISettingsLayoutTests {
    @Test func modelPickerKeepsTheSearchFieldVisibleAndLimitsTheListToSevenRows() {
        let models = (1...100).map { "provider/long-model-name-\($0)" }
        for scheme in [ColorScheme.light, .dark] {
            for count in [0, 1, 7, 100] {
                let picker = AIModelPicker(models: Array(models.prefix(count)), loading: false,
                                           selection: models[0], select: { _ in })
                    .environment(\.colorScheme, scheme)
                let size = NSHostingView(rootView: picker).fittingSize
                #expect(size.width == 382)
                #expect(size.height > 75 && size.height <= 302)
                if count >= 7 { #expect(size.height == 301) }
            }
        }
    }

    @Test func longNamesFitTheSettingsCardInBothLanguagesAndThemes() {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let store = AppStore(persistence: RepoStorePersistence(baseDirectory: directory))
        let model = String(repeating: "provider/model-long-name-", count: 6)
        store.settings.aiConfig.model = model
        store.settings.saveAIProfile(named: String(repeating: "Private account ", count: 8))
        for language in AppLanguage.allCases {
            for scheme in [ColorScheme.light, .dark] {
                let rows = VStack(spacing: 10) {
                    AIProfileRow()
                    AIModelRow(selection: .constant(model), list: AIModelList(), refresh: {})
                }
                .environment(store)
                .environment(\.appLanguage, language)
                .environment(\.colorScheme, scheme)
                .frame(width: 548)
                .fixedSize(horizontal: false, vertical: true)
                let host = NSHostingView(rootView: rows)
                let size = host.fittingSize
                #expect(size.width == 548)
                #expect((70...82).contains(size.height))
            }
        }
    }
}

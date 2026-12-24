import Foundation
import Testing
@testable import GitX

struct RepositoryExternalAppTests {
    private let grokBuild = URL(fileURLWithPath: "/Applications/Grok Build.app", isDirectory: true)
    private let cursor = URL(fileURLWithPath: "/Applications/Cursor.app", isDirectory: true)

    @Test func prefersGrokBuildWhenBothAreInstalled() {
        let app = RepositoryExternalApp.grokBuild
        let selected = app.selectApplication(from: [cursor, grokBuild])
        #expect(selected == grokBuild)
        #expect(app.name(for: selected) == "Grok Build")
    }

    @Test func fallsBackToCursorAndUsesItsName() {
        let app = RepositoryExternalApp.grokBuild
        let selected = app.selectApplication(from: [cursor])
        #expect(selected == cursor)
        #expect(app.name(for: selected) == "Cursor")
    }

    @Test func rejectsUnknownEditorBundle() {
        let other = URL(fileURLWithPath: "/Applications/Other.app", isDirectory: true)
        #expect(RepositoryExternalApp.grokBuild.selectApplication(from: [other]) == nil)
    }

    @Test func listsOnlyInstalledAppsInMenuOrder() {
        let ghostty = URL(fileURLWithPath: "/Applications/Ghostty.app", isDirectory: true)
        let vsCode = URL(fileURLWithPath: "/Applications/Visual Studio Code.app", isDirectory: true)
        let installed: [RepositoryExternalApp: URL] = [.vsCode: vsCode, .ghostty: ghostty]

        let apps = RepositoryExternalApp.installed { installed[$0] }

        #expect(apps.map(\.app) == [.ghostty, .vsCode])
        #expect(apps.map(\.url) == [ghostty, vsCode])
        #expect(RepositoryExternalApp.installed { _ in nil }.isEmpty)
    }
}

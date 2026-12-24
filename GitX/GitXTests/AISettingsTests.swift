import Foundation
import Testing
@testable import GitX

struct AIProfileTests {
    private let account = AIConfig(isEnabled: true, preset: .custom, baseURL: "https://example.test/v1",
                                   apiKey: "first-key", model: "alpha", systemPrompt: "Shared prompt")

    @Test func oldSettingsKeepTheirExistingConnection() throws {
        let data = try JSONEncoder().encode(["aiConfig": account])
        let settings = try JSONDecoder().decode(AppSettings.self, from: data)
        #expect(settings.aiProfiles.isEmpty)
        #expect(settings.aiConfig == account)
    }

    @Test func accountsAtSameEndpointSurviveRelaunchAndSwitchAtomically() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let persistence = RepoStorePersistence(baseDirectory: folder)
        var settings = AppSettings(aiConfig: account)
        settings.saveAIProfile(named: "  Work  ")
        settings.aiConfig.editAPIKey("second-key")
        #expect(settings.aiConfig.model.isEmpty)
        #expect(settings.currentAIProfile == nil)
        settings.aiConfig.model = "beta"
        settings.saveAIProfile(named: "Home")
        persistence.saveSettings(settings)

        var restored = persistence.loadSettings()
        #expect(restored.aiProfiles.map(\.name) == ["Work", "Home"])
        #expect(restored.currentAIProfile?.name == "Home")
        let work = try #require(restored.aiProfiles.first)
        restored.selectAIProfile(work)
        #expect(restored.aiConfig == account)
        restored.aiConfig.isEnabled = false
        restored.aiConfig.systemPrompt = "New prompt"
        let home = try #require(restored.aiProfiles.last)
        restored.selectAIProfile(home)
        #expect(restored.aiConfig.apiKey == "second-key")
        #expect(restored.aiConfig.model == "beta")
        #expect(!restored.aiConfig.isEnabled)
        #expect(restored.aiConfig.systemPrompt == "New prompt")
    }

    @Test func editingAndDeletingProfilesPreservesUnrelatedSettings() throws {
        var settings = AppSettings(aiConfig: account)
        settings.saveAIProfile(named: "   ")
        #expect(settings.aiProfiles.isEmpty)
        settings.saveAIProfile(named: "Work")
        settings.aiConfig.model = "new"
        #expect(settings.aiProfiles.first?.model == "alpha")
        settings.saveAIProfile(named: "Work")
        #expect(settings.aiProfiles.count == 1)
        #expect(settings.currentAIProfile?.model == "new")
        let work = try #require(settings.currentAIProfile)
        settings.startNewAIProfile()
        #expect(settings.aiConfig.apiKey.isEmpty)
        #expect(settings.aiConfig.model.isEmpty)
        settings.aiConfig = account
        settings.saveAIProfile(named: "Personal")
        settings.deleteAIProfile(work)
        #expect(settings.aiConfig == account)
        let personal = try #require(settings.currentAIProfile)
        settings.deleteAIProfile(personal)
        #expect(settings.aiProfiles.isEmpty)
        #expect(settings.aiConfig.baseURL.isEmpty)
        #expect(settings.aiConfig.apiKey.isEmpty)
        #expect(settings.aiConfig.isEnabled)
        #expect(settings.aiConfig.systemPrompt == account.systemPrompt)
    }

    @Test func sameHostSuggestsDistinctNamesAndAllowsEnteringTheKeyFirst() {
        var settings = AppSettings(aiConfig: account)
        settings.saveAIProfile(named: settings.suggestedAIProfileName)
        settings.startNewAIProfile()
        settings.aiConfig.editAPIKey("other-key")
        settings.aiConfig.editBaseURL(account.baseURL)
        #expect(settings.aiConfig.apiKey == "other-key")
        settings.aiConfig.model = "alpha"
        settings.saveAIProfile(named: settings.suggestedAIProfileName)
        #expect(settings.aiProfiles.map(\.name) == ["example.test", "example.test (2)"])
        #expect(settings.aiProfiles.first?.apiKey == account.apiKey)
    }

    @Test func switchingHostsOrDowngradingTransportClearsOldAccount() {
        var config = account
        config.editBaseURL("https://example.test/other")
        #expect(config.apiKey == account.apiKey)
        #expect(config.model.isEmpty)
        for url in ["https://other.test/v1", "http://example.test/v1", "https://example.test:8443/v1", ""] {
            config = account
            config.editBaseURL(url)
            #expect(config.apiKey.isEmpty)
            #expect(config.model.isEmpty)
        }
    }
}

@MainActor
struct AIModelRefreshTests {
    private let account = AIConfig(isEnabled: true, preset: .custom, baseURL: "https://example.test/v1",
                                   apiKey: "first-key", model: "alpha")

    @Test func onlyReadyAccountsRefreshAutomatically() async {
        let list = AIModelList()
        var config = account
        config.isEnabled = false
        #expect(!AIModelRequest(config).canAutoLoad)
        config.isEnabled = true
        config.apiKey = ""
        #expect(!AIModelRequest(config).canAutoLoad)
        #expect(AIModelRequest(AIConfig(isEnabled: true)).canAutoLoad)
        #expect(AIModelRequest(account).canAutoLoad)
        await list.load(AIModelRequest(config), delay: .zero) { _ in
            Issue.record("Incomplete accounts should not auto-refresh")
            return []
        }
        await list.load(AIModelRequest(config, refresh: 1)) { _ in ["local"] }
        #expect(list.models == ["local"])
    }

    @Test func cancellingDuringDebounceSkipsTheNetwork() async {
        let list = AIModelList()
        let task = Task {
            await list.load(AIModelRequest(account), delay: .seconds(10)) { _ in
                Issue.record("Superseded input must not start a request")
                return []
            }
        }
        await Task.yield()
        task.cancel()
        await task.value
        #expect(!list.loading)
        #expect(list.error == nil)
    }

    @Test func lateResponseCannotReplaceNewAccountModels() async {
        let list = AIModelList()
        var next = account
        next.apiKey = "second-key"
        let latest = AIModelRequest(next)
        await list.load(AIModelRequest(account), delay: .zero) { _ in
            await list.load(latest, delay: .zero) { config in
                #expect(config.apiKey == "second-key")
                return ["beta"]
            }
            return ["stale"]
        }
        #expect(list.models == ["beta"])
        #expect(!list.loading)
        #expect(list.error == nil)
    }
}

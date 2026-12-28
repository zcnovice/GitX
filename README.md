# GitX

<p align="center">
  <strong>A lightweight, modern native macOS Git client built with SwiftUI &amp; AppKit.</strong><br/>
  A fast, low-memory, frosted-glass alternative to Sourcetree.
</p>

<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/platform-macOS%2015.5%2B-0A84FF?style=flat-square&logo=apple">
  <img alt="Architecture" src="https://img.shields.io/badge/arch-Apple%20Silicon%20%26%20Intel-111827?style=flat-square&logo=apple">
  <img alt="Swift" src="https://img.shields.io/badge/Swift-5%20%7C%20SwiftUI%20%2B%20AppKit-F05138?style=flat-square&logo=swift">
  <img alt="License" src="https://img.shields.io/badge/license-MIT-22C55E?style=flat-square">
</p>

<p align="center">
  <strong>English</strong> | <a href="README.zh-CN.md">简体中文</a> | <a href="docs/USER_GUIDE.md">📖 User Guide (中文)</a> | <a href="CHANGELOG.md">📋 Changelog</a>
</p>

<p align="center">
  <img src="docs/images/guide/history-split-en.jpg" alt="GitX History with the branch list, commit graph and diff on macOS" width="100%">
</p>

---

## Why GitX?

Legacy macOS Git clients like Sourcetree often suffer from dated interfaces and heavy memory usage when multiple repositories stay open, while Electron-based alternatives can feel equally sluggish. **GitX** is built natively from the ground up with **SwiftUI + AppKit** and the system `git` CLI to be **fast, crisp, capable, and effortless**.

### Four Key Advantages

1. **Ultra-Low Memory Footprint (10×–18× Less RAM)** — Typically uses only **~76–100+ MB** across multiple open repositories, compared to **1.43 GB** in Sourcetree under the same workload.
2. **True Native macOS Frosted-Glass Experience** — Zero Electron overhead; features ambient canvas accents, Light / Dark / System themes (`⇧⌘D`), custom per-repo icons, native `NSVisualEffectView` frosted-glass context menus & confirmation sheets, and universal Apple Silicon + Intel builds.
3. **Full Coverage of Everyday & Advanced Workflows** — Browser-grade multi-tab/multi-window tear-off, IDEA-style changelists, Git Worktree parallel development, visual merge conflict resolution, File History / Git Blame / full historical file trees, revision comparison, and contribution heatmaps in one cohesive app.
4. **100% Native System `git` & Zero-Friction Onboarding** — Runs non-sandboxed directly on top of your system `git` CLI (seamlessly honoring SSH keys/agents, GPG signing, `~/.gitconfig`, Git Hooks, and LFS), with **one-click Sourcetree migration**, instant bilingual UI, and zero-dependency auto-updates.

### Measured Memory Usage: GitX vs. Sourcetree

<table>
  <tr>
    <th align="center">GitX (Native SwiftUI + AppKit)</th>
    <th align="center">Sourcetree</th>
  </tr>
  <tr>
    <td align="center">
      <img src="docs/images/memory-gitx.png" alt="GitX Memory Usage: 76 MB" width="400"><br/>
      <strong>76 MB</strong>
    </td>
    <td align="center">
      <img src="docs/images/memory-sourcetree.png" alt="Sourcetree Memory Usage: 1.43 GB" width="400"><br/>
      <strong>1.43 GB</strong>
    </td>
  </tr>
</table>

### At a Glance: GitX vs. Sourcetree

| Feature | GitX | Sourcetree |
| :--- | :--- | :--- |
| **Memory Usage** | **~76–100+ MB** (measured at 76 MB) | **1.43 GB** in the same workload |
| **UI & Theming** | Modern frosted-glass UI, glass context menus & dialogs, Light/Dark/System themes, custom repo icons | Legacy desktop layout |
| **Changelists & Patches** | IDEA-style file changelists, "Do Not Commit" protection, exclusive group commit, collapsible file tree & Unified Patch export | Staging area only |
| **Multi-Window & Tabs** | Pinned tabs, `⌃Tab` MRU switch, drag-to-tear-off windows, cross-window tab transfer & double-click titlebar zoom | Standard window tabs |
| **Worktrees** | Visual creation, parent-child sidebar grouping, jump to occupied branch, lock/move/remove & prune | CLI or limited |
| **Conflict Resolution** | Block-by-block visual resolver (ours/theirs/both/edit), `diff3` common ancestor, binary & delete/modify handling | Relies on external tools |
| **Diff Rendering** | AppKit `NSTableView`-virtualized diff view, inline word highlights, fast large-file truncation | Standard diff viewer |
| **Code Inspection** | File History (`--follow`), virtualized Git Blame (heat strip & back stack), full historical file tree & single-file restore | Basic log & blame |
| **Revision Compare** | Unified compare sheet (branches, remotes, tags, commits, stashes, working tree), `A..B`/`A...B`, `⌘`-click inline compare & pinned base | Basic two-commit diff |
| **Built-in Analytics** | Global & per-repo 52/53-week Contribution Heatmap, streaks, 12-week trends, contributors & hot files | Not built-in |
| **AI Commit Messages** | Built-in support for Ollama (local), OpenAI, DeepSeek & custom OpenAI-compatible APIs | Not built-in |
| **Real-Time Sync & Updates** | Smart `FSEvents` classification (preserves selection), GitHub Releases updater with SHA-256 verification | Basic refresh & external framework |
| **Sourcetree Migration** | One-click import of repositories & folder groups from `browser.plist` | — |
| **Bilingual UI** | Instant runtime switch between English & Simplified Chinese | System-level only |

---

## Feature Overview

GitX covers everyday and advanced macOS Git workflows across **6 core pillars**:

### 1. Repository Management, Multi-Tab & Multi-Window
- **Global Overview (`⌘1`)**: Cross-repo KPI banner, compact contribution heatmap, status filters (All / Dirty / Unpushed / Missing), card grid / compact list toggle, one-click **Fetch All** (`⇧⌘F`), and missing-repo cleanup.
- **Effortless Migration & Organization**: One-click import from Sourcetree's `browser.plist`, batch folder scanning, URL cloning, drag-and-drop sidebar groups, pinned repos, custom repo icons, and the `⌘K` Quick Switcher.
- **HTTPS sign-in** — Clone, fetch, pull and push use your configured Git credential helpers first. If credentials are missing, enter a username and password or personal access token in GitX. Saving is optional.
- **Browser-Grade Multi-Tab & Multi-Window**: Pinned tabs, `⌃Tab` MRU quick switch, `⇧⌘[` / `⇧⌘]` tab cycling, `⇧⌘W` close tab, drag-to-tear-off standalone windows, cross-window tab transfer with live drop highlights, and double-click titlebar zoom/restore.
- **Smart Real-Time Refresh (`FSEvents`)**: Separates worktree edits from `.git` metadata updates (including shared worktree metadata), automatically syncing external CLI/IDE commits while preserving your active selection.

### 2. Changes, Changelists & AI Commit Assistant
- **Line staging and image comparison** — In Staging, select lines across hunks to stage, unstage or discard them. Compare code in synchronized panes and images side by side, with a slider or as an overlay.
- **IDEA-Style Changelists**: Toggle smoothly between **Changelists** and traditional **Staging Area** modes; organize files into custom color-coded groups alongside a dedicated **New / Unversioned** section, drag-and-drop across groups, and toggle flat vs. **collapsible directory tree** views.
- **Do Not Commit Protection**: Shield local configs or debug files from accidental commits; protected paths are remembered and automatically re-grouped on future edits.
- **Exclusive Group Commit & Patch Workflow**: Commit a single changelist exclusively with automatic draft sync and composer focus; rollback, shelve/stash, or export/copy full **Unified Patches** (`.patch`, supporting tracked and untracked files) per group or file.
- **Commit scope** — A changelist commit includes the full working copy of each selected file and preserves staged content outside the selection, including on the first commit. Use Staging to commit only staged edits.
- **Filtered files (macOS, unreleased)** — Filtering does not change what you commit. Changes and History show a live count of filtered-out files in the commit. Review their paths before continuing, or turn off the confirmation in Settings → General without hiding the count.
- **Virtualized Diff & Hunk Actions**: AppKit `NSTableView`-powered diff viewer for large files with inline word-level highlights, fast truncation previews for oversized untracked files, `⌘C` copy selected lines, and hunk-level stage, unstage, and discard.
- **Commit Composer & AI Assistant**: `⌘Return` quick commit, Amend, one-click clear commit draft (preserving other changelists' drafts), push-after-commit (with push destination confirmation when local and upstream branch names differ), and built-in **AI commit message generation** supporting **Ollama (local)**, **OpenAI**, **DeepSeek**, and custom OpenAI-compatible gateways (including proxy `body`-wrapped responses) with named AI profiles and a dynamic `/models` picker.

### 3. Visual Commit Graph, Branches & Worktrees
- **Rebase and recovery** — Reorder, edit, combine or drop commits with interactive rebase. Use Reflog to inspect past operations and create a recovery branch.
- **Resizable branch panel** — Drag the handle on the right edge of the branch panel or double-click it to reset. Changes and History share a saved width per repository. Hover over a branch to see its full name.
- **History layout (macOS & Windows)** — Use the three controls next to **Refs** to show the graph, both panes, or just the details and diff. GitX remembers the mode and both divider positions for each repository, supports jumping to commits from File History / Blame / Compare without clearing filters, and opens two-commit comparisons with `⌘`-Click (macOS) / `Ctrl`-Click (Windows).
- **Interactive Commit Graph (`⌥2`)**: Topological multi-branch graph with a pinned real-time **Working Copy (WIP)** row, scope/remote filters, message search, and a collapsible **Branch / Worktree / Stash / Tag drawer (`⌥⌘B`)**.
- **Complete Git Actions**: Pull (merge / `--rebase`), Push (`--tags` / confirmed `--force-with-lease`), Fetch (prune), branch & tag creation, merge, clean merged branches, Cherry-pick, Revert, Reset (Soft / Mixed / Hard), and per-repo identity/remote settings.
- **Smart Remote Branch Tracking & Unified Branch Creation**: Double-click a remote branch (or click **Switch or Track**) to reuse the unique local tracking branch or jump to the worktree occupying it; unified **New Branch** sheet (`Current` / `Remote` / `Commit`) with remote search, commit preview, last repo fetch timestamp, manual **Fetch branches** & optional **Fetch latest tip before creating**, optional `--track`, existing tracking / same-name branch list, real-time name & ref-path conflict validation, and input retention on failure for retry; context menus also offer **New Tracking Branch…** and **Checkout Remote (Detached HEAD)**; safe **Choose Push Destination** confirmation when local and upstream branch names differ (preserving original tracking and never overwriting an existing same-name remote branch).
- **Stash Management**: Save with optional untracked files (`-u`), inline diff previews, Apply, Pop, Drop, and compare against working tree.
- **Git Worktree Parallel Development**: Work on multiple branches simultaneously in separate directories without stashing or re-cloning; linked worktrees nest under their parent repository in the sidebar, with one-click jump to occupied branches, lock/unlock, move, remove, and prune.

### 4. Visual Merge Conflict Resolution
- **In-Progress Operation Banner**: Tracks remaining conflicts across Merge, Rebase, Cherry-pick, and Revert with quick jump, continue/complete, and abort actions.
- **Block-by-Block Resolution**: Choose **Accept Ours**, **Accept Theirs**, **Both** (either order), or **Edit** manually, inspect the **`diff3` common ancestor (Base)**, reload from disk, open in external editor, and save & mark resolved in one click.
- **Whole-File Conflicts**: Clear version choices for binary and delete/modify conflicts.

### 5. Code Inspection, Historical File Tree & Revision Compare
- **File History**: Full commit timeline for any tracked file with optional `--follow` rename tracking, search, **Diff / Source / vs Working** previews, copy, export, and confirmed single-file restore (working tree only, preserving the index).
- **Git Blame**: Virtualized `NSTableView` attribution with commit-age heat strips, merged contiguous blocks, orange `WIP` highlights, click-to-highlight matching commits, live search jump, and a **Blame Previous / Back** history stack.
- **Historical File Tree**: Switch to **File Tree** inside any commit to browse the complete repository tree without switching branches, filter with auto-expand, inspect file sizes, preview source or diff vs. working tree, export, and restore individual files.
- **Branch & Revision Compare**: Unified frosted-glass sheet supporting local/remote branches, tags, commits, stashes, and working tree with searchable endpoint pickers, swap direction (`⇄`), **Direct (`A..B`)** vs. **Branch Changes (`A...B`)** toggle, files/commits tabs, and nested File History / Blame.
- **`⌘`-Click Inline Compare & Pin Base**: Hold `⌘` and click two commits in History for instant inline comparison, or **Pin as Compare Base** to compare across distant or mixed revision types.

### 6. Contribution Analytics, Bilingual UI & Auto-Updates
- **Analytics Dashboards (`⌘2` / `⌥4`)**: Single-`Canvas` 52/53-week Contribution Heatmap, current & longest streaks, 12-week commit trends, repository breakdown, contributor distribution, and hot-file churn rankings.
- **Instant Bilingual UI & Settings (`⌘,`)**: Follow the system language or choose English or Simplified Chinese. In **AI Assistant → Commit language**, match the app or set a separate language for commit messages. Custom system prompts are preserved. GitX also detects your system `git` path and version.
- **Zero-Dependency Auto-Updates**: Checks GitHub Releases (on launch or manually), prioritizing the `latest.json` update manifest with GitHub API rate-limit fallback, with skip-version support, Markdown-rendered release notes, download progress, **SHA-256 verification**, quarantine cleanup, and atomic in-place replacement & relaunch (safe `.dmg` fallback outside writable targets).

---

## Interface Gallery

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/dashboard.jpg" alt="Global Overview Dashboard" width="100%"><br/>
      <strong>Global Overview (<code>⌘1</code>)</strong><br/>
      <sub>Multi-repo KPIs, mini heatmap, filters &amp; Fetch All</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/dark-mode.jpg" alt="Dark Frosted-Glass Mode" width="100%"><br/>
      <strong>Dark Frosted-Glass Mode (<code>⇧⌘D</code>)</strong><br/>
      <sub>Native Light / Dark / System themes &amp; commit graph diff</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/changes-changelists.jpg" alt="Changelists and Do Not Commit Protection" width="100%"><br/>
      <strong>Changelists &amp; Protection (<code>⌥1</code>)</strong><br/>
      <sub>IDEA-style grouping, Do Not Commit lock &amp; AI commit composer</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/conflict-resolver.jpg" alt="Visual Conflict Resolver" width="100%"><br/>
      <strong>Visual Conflict Resolver</strong><br/>
      <sub>Block-by-block Ours/Theirs/Both/Edit with <code>diff3</code> base view</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/branch-compare.jpg" alt="Branch and Revision Compare" width="100%"><br/>
      <strong>Branch &amp; Revision Compare</strong><br/>
      <sub>Searchable pickers, <code>⇄</code> swap &amp; <code>A..B</code> / <code>A...B</code> modes</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/commit-compare.jpg" alt="Inline Two-Commit Comparison" width="100%"><br/>
      <strong>Inline Two-Commit Compare (<code>⌘</code>-Click)</strong><br/>
      <sub>Hold <code>⌘</code> to click two commits for instant inline diff</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/file-history.jpg" alt="File History Inspector" width="100%"><br/>
      <strong>File History &amp; Git Blame</strong><br/>
      <sub><code>--follow</code> renames, heat strip, back stack &amp; safe restore</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/historical-file-tree.jpg" alt="Historical File Tree Browser" width="100%"><br/>
      <strong>Historical File Tree Browser</strong><br/>
      <sub>Browse full repo trees &amp; restore files without switching branches</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/worktrees-view.jpg" alt="Worktrees Management" width="100%"><br/>
      <strong>Worktree Management (<code>⌥3</code>)</strong><br/>
      <sub>Parent-child sidebar grouping, jump, lock, move &amp; prune</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/stats-dashboard.jpg" alt="Global Commit Statistics and Heatmap" width="100%"><br/>
      <strong>Analytics &amp; Heatmap (<code>⌘2</code>)</strong><br/>
      <sub>52-week heatmap, streaks, 12-week trends &amp; hot files</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center" valign="top">
      <img src="docs/images/guide/branch-track-en.jpg" alt="Track a remote branch" width="100%"><br/>
      <strong>Track a remote branch</strong><br/>
      <sub>Check the starting commit, local name and tracking options.</sub>
    </td>
    <td width="50%" align="center" valign="top">
      <img src="docs/images/guide/branch-push-en.jpg" alt="Choose a push destination" width="100%"><br/>
      <strong>Choose a push destination</strong><br/>
      <sub>Update the upstream or create a remote branch matching the local name.</sub>
    </td>
  </tr>
</table>

<p align="center">
  <strong>Looking for a step-by-step handbook?</strong> 👉 Check the <a href="docs/USER_GUIDE.md"><strong>GitX User Guide (Chinese, <code>docs/USER_GUIDE.md</code>)</strong></a><br/>
  <sub>Find shortcuts and step-by-step examples, including a <a href="docs/USER_GUIDE.md#history-layout">visual guide to the three History layouts</a>.</sub>
</p>

---

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `⌘K` | Quick Switch Repository |
| `⌃Tab` | Switch to Previous (MRU) Repository |
| `⇧⌘[` / `⇧⌘]` | Previous / Next Open Tab |
| `⇧⌘W` | Close Current Repository Tab |
| `⌘1` / `⌘2` | Global Overview / Statistics |
| `⌥1` / `⌥2` / `⌥3` / `⌥4` | Changes / History / Branches & Stashes / Repository Stats |
| `⌘Return` | Commit (or Amend / Commit & Push) |
| Double-click a commit | Open both panes from graph-only mode |
| Double-click a History divider | Restore the default position of that divider |
| `⌘ + Click Commit` | Select two commits in History for inline comparison |
| `⌘C` | Copy selected lines in Diff view |
| `Esc` | Close active modal (Quick Switcher, File History, Blame, Compare) |
| `⌘\` | Toggle Sidebar |
| `⌥⌘B` | Show / Hide Branch Drawer |
| `⇧⌘D` | Toggle Dark / Light Mode |
| `⌘N` | New Window |
| `⇧⌘O` | Add Local Repository |
| `⇧⌘N` | Clone from URL |
| `⌘R` | Refresh All Repositories |
| `⇧⌘F` | Fetch All Repositories |
| `⌘,` | Open Settings |

> See the full shortcut and gesture table (with scopes and version introduced) in [docs/USER_GUIDE.md](docs/USER_GUIDE.md#二全部快捷键与鼠标手势总表).

---

## Requirements & Installation

### System Requirements

- **macOS 15.5** or later (Apple Silicon & Intel)
- System `git` installed (pre-installed with Xcode Command Line Tools)
- **Xcode 16+** (only required when building from source)

### Option 1: Install from GitHub Releases (Recommended)

1. Download the matching `.dmg` from the [Releases](https://github.com/zcnovice/GitX/releases) page based on your Mac architecture:
   - **Apple Silicon (M-series)**: `GitX-v*-arm64.dmg` (for `v0.2.0`: `GitX-v0.2.0.dmg`) or `GitX-v*-universal.dmg`
   - **Intel (`x86_64`)**: `GitX-v*-x86_64.dmg` (for `v0.2.0`: `GitX-v0.2.0-x86_64.dmg`) or `GitX-v*-universal.dmg`
2. Open the `.dmg` and drag **GitX.app** into your `/Applications` folder.
3. Because open-source builds may be distributed without Apple Developer ID notarization, if macOS displays *"cannot be verified"* or *"is damaged"* on first launch, remove the quarantine attribute and relaunch:

```bash
xattr -cr /Applications/GitX.app
```

4. To verify the binary architecture of an installed copy:

```bash
lipo -info /Applications/GitX.app/Contents/MacOS/GitX
```

Output shows `arm64` (Apple Silicon), `x86_64` (Intel), or `x86_64 arm64` (Universal).

5. Once installed in `/Applications`, future releases can be checked, verified (SHA-256), and installed directly from inside GitX (**GitX → Check for Updates...** or **Settings → Software Updates**).

> **Upgrade note**: If you are upgrading from `v0.1.2` or `v0.1.3`, save your work, quit GitX completely, then drag the new `GitX.app` from the DMG into Applications. See [CHANGELOG.md](CHANGELOG.md#014---2026-12-23) for details.

### Option 2: Build from Source

```bash
git clone https://github.com/zcnovice/GitX.git
cd GitX
open GitX/GitX.xcodeproj
```

Select the **GitX** scheme in Xcode and press `⌘R` to build and run.

Or run unit and integration tests from the terminal:

```bash
xcodebuild test -project GitX/GitX.xcodeproj -scheme GitX -destination 'platform=macOS' -only-testing:GitXTests
```

> **Note on App Sandbox**: GitX intentionally disables App Sandbox so it can invoke system `git`, read `~/.ssh` and `~/.gitconfig`, and execute repository Git Hooks without restriction.

---

## Project Structure

```text
GitX/
├── GitX/
│   ├── Assets.xcassets/       # AppIcon and AccentColor
│   ├── DesignSystem/          # Theme, GlassContextMenu, GlassConfirmSheet
│   ├── Models/                # AppSettings, ChangeList, ContributionStats, GitBranch, GitCommit, GitCompare, GitDiff,
│   │                          # GitConflict, GitFileChange, GitFileInspection, GitWorktree, Repository
│   ├── Services/              # GitRunner, GitService, BranchOperations, BranchPush, AppUpdateService, DiffParser,
│   │                          # CommitGraphLayout, DirectoryWatcher, StatsService, AICommitService, SourcetreeImporter,
│   │                          # RepoStorePersistence, RepoIconCache, Localization
│   ├── State/                 # AppStore, WindowSession, RepositoryWorkspaceModel
│   ├── Views/
│   │   ├── Dashboard/         # GlobalDashboardView
│   │   ├── Settings/          # SettingsView
│   │   ├── Sheets/            # CreateBranchSheet, BranchPushSheet, ExistingTrackingBranches, CompareRevisionsSheet,
│   │   │                      # FileInspectorSheet, ChangeListSheet, UpdateSheet, CloneRepoSheet, QuickSwitcherOverlay,
│   │   │                      # RepoActionSheets, ScanReposSheet, SourcetreeImportSheet, WorktreeSheets
│   │   ├── Sidebar/           # SidebarView
│   │   ├── Stats/             # ContributionHeatmapView, StatsDashboardView
│   │   ├── Workspace/         # ActiveRepoTabBar, BlameTableView, BranchesStashesView, ChangesView, DiffView,
│   │   │                      # HistoricalCodeView, HistoryView, ConflictResolverView, RepoRefDrawerView, RepositoryWorkspaceView
│   │   ├── MainView.swift
│   │   └── WindowTitlebarInteraction.swift
│   ├── ContentView.swift
│   ├── GitX.entitlements
│   └── GitXApp.swift
├── GitXTests/                 # Unit and integration tests
├── GitXUITests/               # UI tests
└── GitX.xcodeproj
```

---

## Release History & Documentation

| Version | Highlights |
| :--- | :--- |
| **[v0.2.2](CHANGELOG.md#022---2026-12-27)** | Both platforms add [side-by-side diffs](docs/USER_GUIDE.md#diff-side-by-side), line staging, image comparison, Reflog recovery and interactive rebase. This release also improves HTTPS sign-in and changelist commits, remembers branch panel width per repository and lets you choose the AI commit language independently. |
| **[v0.2.1](CHANGELOG.md#021---2026-12-25)** | Both platforms add [three History layouts](docs/USER_GUIDE.md#history-layout), per-repository layout persistence, jump-to-commit preserving filters, smart remote branch tracking & unified New Branch sheet, safe push destination confirmation, and `latest.json` update manifest. macOS aligns workspace cards and scrollbar/graph polish. Windows adds macOS-aligned frosted-glass shadows, soft rims & ambient canvas glow, titlebar drag/maximize fix, Markdown updater notes, DPAPI key encryption, memory/startup optimizations, commit ref badges & pagination, inline staging/Amend/Commit & Push, dual-pane inspectors & conflict resolver, session persistence & Simplified Chinese installer. |
| **[v0.2.0](CHANGELOG.md#020---2026-12-24)** | Named AI profiles, dynamic `/models` picker with error redaction, auto-detected editors/terminals, clear commit draft & unified glass menus (macOS & Windows) |
| **[v0.1.6](CHANGELOG.md#016---2026-12-24)** | Windows WinUI 3 UI overhaul aligned with macOS: Bezier commit graph, dual-pane compare, collapsible changelists & context menus, card sheets, checkbox repo import, Settings center & updater fixes |
| **[v0.1.5](CHANGELOG.md#015---2026-12-23)** | Unified branch/revision compare, `⌘`-click inline compare, pinned compare base, File History (`--follow`), virtualized Git Blame & historical file tree |
| **[v0.1.4](CHANGELOG.md#014---2026-12-23)** | Markdown-rendered release notes in updater and hardened upgrade/restart recovery |
| **[v0.1.3](CHANGELOG.md#013---2026-12-23)** | Git Worktree management, visual conflict resolution (`diff3`), operation banners & universal binary builds |
| **[v0.1.2](CHANGELOG.md#012---2026-12-22)** | IDEA-style changelists with Do Not Commit protection, Unified Patch export, GitHub Releases auto-updater & glass context menus |
| **[v0.1.1](CHANGELOG.md#011---2026-12-22)** | Smart `FSEvents` refresh, custom repository icons, instant bilingual UI & glass settings window |
| **[v0.1.0](CHANGELOG.md#010---2026-12-22)** | Initial release: frosted-glass native architecture, multi-tab/multi-window, commit graph, virtualized diff, heatmap analytics & AI commit assistant |

- [Windows Client Guide (GitX.Windows/README.md)](GitX.Windows/README.md) — features, build steps, and unified release workflow for Windows x64 (WinUI 3 + Swift bridge).
- [User Guide (Chinese, `docs/USER_GUIDE.md`)](docs/USER_GUIDE.md) — complete visual handbook covering every feature, version introduced (`v0.1.0`–`v0.2.2`), and keyboard shortcuts.
- [Changelog](CHANGELOG.md) — full version history and release notes.
- [Contributing Guide](CONTRIBUTING.md) — build setup, coding guidelines, and pull request checklist.

## License

This project is licensed under the **MIT License** — Copyright (c) 2026 zcnovice. See the [LICENSE](LICENSE) file for full details.

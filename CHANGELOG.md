# Changelog

All notable changes to **GitX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Filtered commit warning (macOS)** — The Changes and History composers show how many files in the commit are filtered out. Review their paths before committing, or disable the confirmation in General settings while keeping the warning.

## [0.2.2] - 2026-12-27

### Added

- **Side-by-side diffs (macOS & Windows)** — Compare old and new code with synchronized scrolling and fixed line numbers.
- **Line staging (macOS & Windows)** — Select changes across hunks to stage, unstage or discard individual lines.
- **Image diffs (macOS & Windows)** — Preview added and deleted images. Compare revisions side by side, drag a divider across them or adjust the overlay opacity.
- **Reflog recovery (macOS & Windows)** — Review past operations, inspect changes and create a recovery branch from an earlier commit.
- **Rebase (macOS & Windows)** — Rebase onto another branch or use interactive rebase to reorder, reword, edit, combine or drop commits. Continue, skip or abort when Git pauses.
- **Resizable branch panel (#19)** — Drag to resize the branch panel on macOS and Windows, double-click to reset, or hover to read a full branch name. Changes and History share a width preference for each repository.
- **Language preferences (#20)** — GitX for macOS now follows the system language on first launch and preserves existing language choices. On both platforms, AI commit messages can follow the interface or use English or Simplified Chinese independently. Built-in prompts switch languages across LF, CRLF and CR line endings. Custom prompts stay intact.

### Fixed

- **Interactive rebase (macOS & Windows)** — GitX stops outdated plans if the current branch, HEAD or base changes while the dialog is open. Reopen the dialog to review the latest commits.
- **Windows build** — Removed the Swift bridge’s dependency on macOS Diff UI strings and fixed conflicting variable names in the integration tests.
- **HTTPS authentication (#18)** — Both clients now prompt for missing credentials during clone, fetch, pull and push. GitX uses configured Git helpers first and offers optional storage in macOS Keychain or Windows Credential Manager after authentication succeeds.
- **Changelist commits (#17)** — The first macOS commit now leaves unselected staged versions intact. GitX lists new files individually, checks the selection before committing, and stops if a renamed file’s original path has been reused. Both clients clear temporary intent-to-add entries after a failed group commit.

## [0.2.1] - 2026-12-25

### Added

- **History pane focus (macOS & Windows, #16)** — Switch between graph, split and details views without losing the current scroll position or a pending conflict edit. GitX remembers the layout (and split divider positions on Windows) per repository and opens both panes when you jump to a commit from another view.
- **Smart Remote Branch Tracking & Unified Branch Creation (macOS & Windows, #14)** — Double-clicking (or clicking "Switch or Track") on a remote branch reuses the unique local tracking branch or jumps to the worktree occupying it; otherwise opens the unified Create Branch sheet (`Current` / `Remote` / `Commit`) with searchable remote branch & recent commit pickers, commit preview, last repo fetch timestamp, manual "Fetch branches" & optional "Fetch latest tip before creating", optional tracking toggle, existing tracking / same-name branch list with one-click "Set upstream" (preserving existing upstreams), real-time branch name & ref-path conflict validation, and input retention on failure for retry. Context menus retain explicit "New Tracking Branch…" and "Checkout Remote (Detached HEAD)".
- **Safe Push Destination Confirmation (macOS & Windows, #14)** — When pushing (or committing with push-after-commit) on a branch whose local name differs from its upstream name, prompts to choose between pushing to the upstream or creating a new same-name remote branch (without overwriting an existing same-name remote branch), preserving the original tracking relationship; cancelling post-commit push does not undo the local commit.
- **`latest.json` Update Manifest & Rate-Limit Fallback (macOS & Windows, #9)** — Auto-updater prioritizes the CI-synced `latest.json` manifest (with ETag support on Windows) and gracefully falls back when GitHub API rate limits are hit.
- **Windows Commit History Ref Badges, Pagination & Layout Controls** — Display color-coded `HEAD`, tag, local, and remote branch pills inline before commit subjects (with `GitXBridge` `%D` ref parsing), add on-demand `+200` pagination, three-mode focus toggle (`Graph` / `Split` / `Details`) with draggable vertical/horizontal splitters (double-click to reset, persisted per repository), cross-view **Jump to Commit** from File History / Blame / Compare (preserving active search filters via a pinned row), empty-details **Back to split** recovery, and `Ctrl+Click` two-commit comparison.
- **Windows Inline Staging, Amend & Commit-and-Push** — Added inline per-file stage/unstage checkboxes in Changes, plus `Amend` (with automatic last-commit message prefill and message-only amend support) and `Commit & Push` toggles in the commit composer (integrating mismatched-upstream push destination confirmation and `--force-with-lease` for amended pushes).
- **Windows Widescreen Dual-Pane Inspectors & Conflict Resolver** — Upgraded File History, Git Blame, Historical File Tree, and Conflict Resolver to widescreen interactive dual-pane dialogs with virtualized `ItemsRepeater` previews and bulk All Ours / All Theirs actions.
- **Windows Session Persistence, Adaptive Tab Bar & Chinese Installer** — Persist window size, maximized state, open tabs, and active tab across launches; switched the top tab bar to an adaptive layout; bundled a Simplified Chinese Inno Setup language overlay (`ChineseSimplified.isl`) with automatic OS language detection.

### Changed

- **Workspace cards (macOS, #16)** — Aligned spacing and corners in Changes, History, Branches and Stats. File filters and history search now sit inside their respective cards. History controls switch to a compact layout in narrow windows.
- **History navigation (macOS, #16)** — Double-click a commit to open both panes or Command-click a second commit to compare. A jump to a commit outside the loaded results now shows a separate row without clearing filters. Empty details offer a way back to split view.
- **Windows Frosted-Glass Elevation & Ambient Canvas Polish** — Added native WinUI 3 `ThemeShadow` elevation shadows across floating workspace, dashboard, branches, and statistics cards; replaced harsh card borders with whisper-soft glass rims (`GitXCardBorderBrush`) and `16px` rounded corners; added macOS-inspired ambient radial canvas glows and sidebar gradient; upgraded Commit Details Changed/File Tree toggle to a full-width segmented pill with changed-file count.
- **Overview & Statistics Scroll Performance (macOS, #11)** — Unified repository filter rules with single-pass stats calculation, lighter shadows on overview/stats cards, lightweight scroll-time bottom toolbar transitioning to frosted glass on settle, and restored hover actions / heatmap pointer tracking after scrolling settles.
- **Glass Card & Split-Pane Polish (macOS, #12)** — Fixed frosted-glass card corner overflow and introduced a floating capsule split-pane drag handle.
- **Installation Docs (#13)** — Documented Apple Silicon / Intel DMG selection and `lipo -info` architecture verification.

### Performance

- **Windows Memory, Startup & Batch Staging Optimization** — Cached global `GitXPalette` brushes/gradients/fonts; enabled low-memory Workstation GC (`System.GC.ConserveMemory=5`, `RetainVMGarbageCollection=false`); released inactive/collapsed view trees on navigation and dialog close; eliminated duplicate renders; lazy-built context menus and collapsed drawer/changelist sections; virtualized Revision Compare diff lists; parallelized repository quick summaries and multi-repo statistics (skipping hot-file scans on Overview); batched multi-file stage/unstage into chunked Git invocations.

### Security

- **Windows DPAPI AI API Key Storage** — Encrypted locally persisted AI assistant and profile API keys using Win32 DPAPI (`CryptProtectData`, current-user scope) with seamless migration from legacy plaintext `workspace.json`.

### Fixed

- Added zero-dependency Markdown rich-text rendering with duplicate title stripping to the Windows update dialog, split incomplete-download vs. SHA-256 mismatch error messages, added a Settings **Recheck** button, and cleared in-memory release and `latest.json`/API ETag caches on download failure or manual recheck.
- Fixed Windows custom titlebar empty space being consumed by the tab `ScrollViewer`, restoring native window dragging, Aero Snap, and double-click maximize/restore while keeping adaptive horizontal tab scrolling; fixed bottom status bar clipping.

- Hid the gray corner where classic scrollbars meet in macOS code views and added space below the last commit in the graph (#15).
- Fixed macOS merge commits failing to display changed files and losing status (#8).
- Fixed macOS sidebar title narrow-width wrapping and bottom-left refresh button off-center rotation (#10).

## [0.2.0] - 2026-12-24

### Added

- **Named AI Profiles & Dynamic Model Picker (macOS & Windows)** — Save, switch, and delete multiple named AI configurations with automatic host-based naming, dynamic `/models` endpoint loading with search and manual input fallback, credential clearing on host changes, and `[REDACTED]` API key masking in connection errors.
- **Installed Editors & Terminals Integration (macOS & Windows)** — Automatically detect installed editors (VS Code, Cursor, Windsurf, Trae, Antigravity, VSCodium, Zed, Sublime Text, JetBrains IDEs, etc.) and terminals (iTerm2/Ghostty/Terminal on macOS; Windows Terminal, PowerShell 7, Windows PowerShell, Git Bash, CMD on Windows) to open repositories or worktrees in one click.
- **One-Click Commit Message Clear (macOS & Windows)** — Quickly clear the active commit message draft without affecting drafts saved for other changelists.
- **Unified Frosted-Glass Menus (macOS)** — Standardized context menus, popovers, and input fields across sidebar, dashboard, tabs, branches, history, blame, diff, compare, worktrees, settings, and updater sheets, marking active items and fixing multi-window menu dismissal.

### Fixed

- Improved revision search feedback and long model list scrolling limits inside Settings.

## [0.1.6] - 2026-12-24

### Added

- **Windows Client (WinUI 3) Visual & UX Overhaul** — Rebuilt the Windows client UI to match macOS GitX across Light/Dark themes with global cobalt blue accent overrides, repository sidebar groups (create/rename/delete/collapse), cross-repository 53-week commit heatmap dashboard, and full context menus across sidebar, dashboard cards, branches drawer, commit history, and changelists.
- **Windows Interactive Compare, Changelists & Action Sheets** — Added widescreen dual-pane Revision Compare (`A..B` / `A...B`, endpoint swap, live diff preview, File History / Blame links), collapsible Changelists/Staging cards with full blank-area/group/file context menus, smooth Bezier commit graph curves with dynamic lane spacing and halo/ring nodes, collapsible branch drawer sections, and card-style sheets for Worktree create/move, Clone/Init repository, Branch/Tag/Stash/Push/Add Remote.
- **Windows Fast Scan & Checkbox Import** — Skipped heavy build/cache/hidden directories during repository scanning, fixed Sourcetree `bookmarks.xml` folder group parsing (`xsi:type="BookmarkFolderNode"`), and replaced auto-import with interactive checkbox selection dialogs showing scan timing, filter, select-new/clear, target group picker, and missing-path toggle.
- **Windows Settings Center & Auto-Updater Fixes** — Added tabbed Settings (General / AI Assistant) with live theme/language switching, auto-watch toggle, Git environment detection, persisted AI config with connection test, and fixed auto-update checks for unsigned open-source CI builds (strict SHA-256 verification retained, signed-to-unsigned downgrades still blocked), GitHub API headers/rate-limit handling, and cancellable download progress dialog.

### Fixed

- Fixed Windows Settings dialog bottom clipping and duplicate repository name disambiguation in sidebar/tabs (`Back/Dev`, `Front/Dev`).
- Switched Windows dashboard refresh to progressive two-phase loading and aligned diff right padding.
- Fixed Windows `SystemAccentColor` fallback purple controls (`ToggleSwitch`, `TextBox` focus indicator, `ListViewItem` selection bar).

## [0.1.5] - 2026-12-23

### Added

- **Branch & Revision Compare** — Unified frosted-glass compare sheet supporting local/remote branches, tags, commits, stashes, and working tree, with searchable endpoint pickers, swap direction (`⇄`), Direct (`A..B`) vs. Branch Changes (`A...B`) mode toggle, ahead/behind commit counts, filterable flat/tree changed-files list, changed commits list, and nested File History / Blame inspection.
- **Inline Two-Commit Comparison (`⌘`-Click)** — Hold `⌘` and click a second commit in History to compare any two commits inline with `Base`/`Target` badges, swap/expand controls, file search, and diff preview, plus **Pin as Compare Base** actions across commits, branches, and tags.
- **File History** — View the full commit timeline of any tracked file with optional `--follow` rename tracking, commit message search, pagination, **Diff / Source / vs Working** previews (including cross-rename diffs), copy, export, jump to commit, and confirmed single-file restore (working tree only, preserving the index).
- **Git Blame** — Virtualized `NSTableView`-backed line-by-line attribution with commit-age heat strips, merged contiguous commit blocks, orange `WIP` highlights for uncommitted edits, click-to-highlight matching commits, live search with jump navigation, and a **Blame Previous** stack for walking older revisions.
- **Historical File Tree Browser** — Toggle between **Changed** and **File Tree** in commit details to browse the complete repository tree at any commit, filter with auto-expand, expand/collapse all directories, preview source or working-tree diff (with binary detection and large-file truncation notice), export, and restore individual files without switching branches.

### Fixed

- Fixed toolbar truncation inside the File History detail pane by keeping the mode switcher at its intrinsic width and compacting secondary actions into icon buttons.
- Commit history badges now use `--decorate=full` so local branches containing slashes (e.g. `feat/...`) display the local branch icon instead of a remote cloud badge.

## [0.1.4] - 2026-12-23

### Changed

- The update window now renders Markdown headings, lists, links, quotes, and code blocks. It also hides duplicate version titles and gives release notes more room.

### Fixed

- GitX now dismisses the update sheet before quitting and cancels installation if the running app fails to exit.
- When upgrading directly from v0.1.2 or v0.1.3, GitX waits for a lingering copy to quit before opening the workspace. If the old window is stuck, the new window offers a recovery option.

### Upgrade note

You can skip v0.1.3. To avoid the restart issue in the older updater, save your work, quit GitX completely, then drag the new GitX.app from the DMG into Applications.

## [0.1.3] - 2026-12-23

### Added

- **Git worktrees** — Create a linked worktree from a branch or commit, open it in a tab or window, and switch to the worktree that already has a branch checked out. The Worktrees tab supports locking, unlocking, moving, removing, and pruning stale records.
- **Visual conflict resolution** — Resolve text conflicts block by block, inspect the common ancestor in `diff3` files, or stage a file after resolving it externally. Binary and delete/modify conflicts offer whole-file choices.
- **In-progress operations** — The workspace banner shows the remaining conflicts and lets you finish or abort a merge, rebase, cherry-pick, or revert.

### Changed

- The sidebar groups linked worktrees under their parent repository. Global repository counts exclude duplicate worktrees, and file monitoring now covers shared Git metadata.
- Release builds now include both Apple silicon (`arm64`) and Intel (`x86_64`) in a universal binary.

### Fixed

- The branch drawer now refreshes the ahead count after commits, pushes, and manual refreshes.
- Narrow windows no longer clip the main workspace or its split panes.
- The AI commit assistant now reads non-streaming responses wrapped in a proxy's `body` object.

## [0.1.2] - 2026-12-22

### Added
- **IDEA-Style Changelists & Collapsible File Tree**:
  - Added file-level changelist model, reconciliation, and persistence (`ChangeList`), supporting custom color-coded groups, active changelist assignment, dedicated **New / Unversioned** grouping, and **Do Not Commit** protection with remembered path auto-grouping.
  - Added drag-and-drop file assignment across changelists, toggleable flat / collapsible directory tree views, and per-changelist exclusive commit selection with automatic commit draft sync, prefill from changelist name/comment, and composer auto-focus.
  - Added per-group and per-file rollback, shelve/stash, open source file, reveal in Finder, collapse/expand all groups, and full **Unified Patch** generation (`GitService.generatePatch`) for exporting `.patch` files or copying patches to clipboard (supporting both tracked and untracked files).
- **Zero-Dependency GitHub Releases Auto-Updater**:
  - Added `AppUpdateService` checking GitHub Releases API on launch (configurable) or manually from the app menu and Settings, with skip-version support, live download progress, SHA-256 checksum verification, quarantine cleanup (`xattr -cr`), and atomic in-place app replacement & relaunch (with safe manual `.dmg` fallback).
  - Added frosted-glass `UpdateSheet`, sidebar new-version badge, and Settings software update card.
- **Window Titlebar Double-Click Maximize & Restore**:
  - Added `WindowTitlebarInteraction` allowing double-clicking blank areas in the sidebar header or top tab bar to smoothly maximize to `screen.visibleFrame` and restore the previous frame while preserving single-click window dragging.
- **Frosted-Glass Floating Context Menus & Confirmation Sheets**:
  - Added `GlassContextMenu` (powered by `NSVisualEffectView` with 9-slice rounded masking, native window shadows, object summary headers, semantic icon badges, inline expandable submenus, and smart edge-flipping), `GlassMenuAnchorButton`, and `GlassConfirmSheet`.
- **Unit & Integration Tests**:
  - Added test suites covering changelist reconciliation/persistence/tree building/scoped commit & stash, Unified Patch generation, exclusive changelist draft sync, semantic version comparison & GitHub Release parsing, SHA-256 verification & install-target evaluation, titlebar zoom clamping, and floating menu edge-flipping layout.

### Changed
- **Changes View Theme Unification**: Replaced legacy system `.contextMenu`, card `Menu`, `.confirmationDialog`, and native commit checkboxes in `ChangesView` with custom frosted-glass menus, confirmation sheets, and themed checkboxes.

## [0.1.1] - 2026-12-22

### Added
- **Smart `FSEvents` Refresh**: Classified filesystem monitoring distinguishing worktree changes from `.git` metadata/ref events, ignoring transient `.lock` and `objects/` churn, with foreground ref-fingerprint checks, automatic external commit syncing, selection preservation, and automatic relative-time refresh.
- **Custom Repository Icons**: Support for setting, scaling, caching, replacing, resetting, and cleaning up custom per-repository icons across the sidebar, tab bar, dashboard, and workspace.
- **Full Runtime Bilingual Support (EN / 简体中文)**: Added localization infrastructure with persisted language preference, legacy settings decoding compatibility, localized date formatting, and complete Chinese/English coverage across dashboard, workspace, stats charts, and sheets.
- **Borderless Frosted-Glass Settings Window**: Added dedicated Settings entry button and redesigned the Settings window with frosted-glass styling.
- **Open-Source Documentation & Licensing**: Added bilingual `README.md` / `README.zh-CN.md` with UI and memory comparison screenshots, `CONTRIBUTING.md`, `CHANGELOG.md`, and MIT `LICENSE`.
- **Unit Tests**: Added coverage for `FSEvents` path classification, external commit sync & selection preservation, custom repository icon lifecycle, and language switching persistence.

### Changed
- **Global Frosted-Glass UI Unification**: Extended the design system with unified glass buttons, text inputs, filter capsules, and sheet containers; refined proportions and row spacing across the main shell, sidebar, active tab bar, overview, stats, workspace subviews, and all modal sheets.

## [0.1.0] - 2026-12-22

### Added
- **Native macOS Architecture**: SwiftUI + AppKit hybrid app powered by async system `git` CLI execution (`GitRunner` + `GitService`) with App Sandbox disabled for full SSH, GPG, Hooks, and LFS compatibility.
- **Modern Frosted-Glass Design System**: Light, Dark, and System theme modes with AppKit appearance synchronization, ambient canvas accents, and quick theme switcher.
- **Multi-Tab & Multi-Window Workspace**: Top active repository tab bar with pinned tabs, MRU quick switch (`⌃Tab`), smooth horizontal scrolling, drag-to-tear-off into standalone windows, and cross-window tab transfer with live drop-target highlights (`WindowSession`).
- **Workspace & Visual Commit Graph**: Repository workspace defaulting to Commit History with a pinned real-time Working Copy (WIP) row, collapsible Branch/Stash/Tag drawer (`⌥⌘B`), topological multi-branch graph layout, and full branch/tag/stash/commit actions.
- **Virtualized Diff & Hunk Staging**: AppKit `NSTableView`-virtualized diff renderer for large files, inline word-level diff highlights, fast truncation previews for oversized untracked files, and hunk-level stage/unstage/discard operations.
- **Sidebar Grouping & Sourcetree Migration**: Drag-and-drop repository grouping in the sidebar, folder scanning, URL cloning, `⌘K` Quick Switcher, and one-click import from Sourcetree's `browser.plist`.
- **Analytics & Contribution Heatmap**: Global and per-repository statistics dashboards with a single-`Canvas` 53-week Contribution Heatmap, current/longest streaks, weekly trend charts, author distribution, and hot-file rankings.
- **AI Commit Message Generator**: Optional OpenAI-compatible commit message generation supporting Ollama (local), OpenAI, DeepSeek, and custom endpoints.
- **App Icon**: Added frosted-glass macOS `AppIcon`.
- **Tests**: Added unit and integration tests covering diff parsing, graph layout, Porcelain v2 parsing, stats calculation, Sourcetree import, tab management, multi-window tear-off/transfer, theme persistence, and large untracked file truncation.

### Performance
- Combined repository status queries and moved diff/large-file preview parsing to background threads.
- Implemented lazy workspace loading, cached lists, virtualized file lists, and single-`Canvas` heatmap rendering with isolated hover states.
- Eliminated top tab bar horizontal-scroll reflow jitter and high-frequency window tracking.

### Fixed
- Fixed macOS sidebar drag-and-drop repository grouping and stale dimmed row opacity after dragging.
- Fixed vertical text wrapping on history branch range controls and truncated stats labels in the sidebar.
- Fixed tab bar layout expansion and replaced drag handling with a native mouse-tracking engine for reliable tear-off and cross-window transfers.

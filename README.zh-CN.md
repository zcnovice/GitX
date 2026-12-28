# GitX

<p align="center">
  <strong>基于 SwiftUI &amp; AppKit 原生打造的轻量、现代化 macOS Git 客户端。</strong><br/>
  更快、更省内存、毛玻璃视觉质感的 Sourcetree 替代方案。
</p>

<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/platform-macOS%2015.5%2B-0A84FF?style=flat-square&logo=apple">
  <img alt="Architecture" src="https://img.shields.io/badge/arch-Apple%20Silicon%20%26%20Intel-111827?style=flat-square&logo=apple">
  <img alt="Swift" src="https://img.shields.io/badge/Swift-5%20%7C%20SwiftUI%20%2B%20AppKit-F05138?style=flat-square&logo=swift">
  <img alt="License" src="https://img.shields.io/badge/license-MIT-22C55E?style=flat-square">
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>简体中文</strong> | <a href="docs/USER_GUIDE.md">📖 完整使用手册（使用字典）</a> | <a href="CHANGELOG.md">📋 更新日志</a>
</p>

<p align="center">
  <img src="docs/images/guide/workspace.jpg" alt="GitX 现代化毛玻璃 macOS 界面预览" width="100%">
</p>

---

## 为什么选择 GitX？

传统 macOS Git 客户端普遍存在界面陈旧、多仓库驻留时内存暴涨的问题；而基于 Electron 的现代客户端往往同样臃肿。**GitX** 从零基于原生 **SwiftUI + AppKit** 与系统 `git` CLI 构建，把**轻快、好看、顺手、功能全**同时做到位。

### 四大核心优势

1. **极致低内存占用（省 10～18 倍）** — 日常多仓库常驻仅约 **76–100+ MB**，对比 Sourcetree 同等场景下的 **1.43 GB** 大幅降低资源开销，开几十个项目也不卡顿。
2. **纯原生 macOS 现代毛玻璃体验** — 不是套壳网页，提供柔和环境光配色、浅色 / 深色 / 跟随系统主题（`⇧⌘D`）、自定义项目图标、`NSVisualEffectView` 毛玻璃悬浮菜单与确认弹窗，并原生支持 Apple Silicon 与 Intel 双架构（Universal）。
3. **覆盖日常与专业全流程** — 浏览器级多标签与撕离多窗口、IDEA 风格变更列表、Worktree 多分支并行开发、可视化合并冲突解决、文件历史 / Git Blame / 历史完整文件树、任意版本对比与提交热力图，一个应用全搞定。
4. **100% 兼容系统原生 `git` & 零成本上手** — 非沙盒直调本机 `git` CLI，无缝沿用 SSH 密钥/代理、GPG 签名、`~/.gitconfig`、Git Hooks 与 LFS；支持**一键导入 Sourcetree 仓库与分组**，中英文双语实时切换，自带零依赖自动更新。

### 实测内存对比：GitX vs. Sourcetree

<table>
  <tr>
    <th align="center">GitX（原生 SwiftUI + AppKit）</th>
    <th align="center">Sourcetree</th>
  </tr>
  <tr>
    <td align="center">
      <img src="docs/images/memory-gitx.png" alt="GitX 内存占用：76 MB" width="400"><br/>
      <strong>76 MB</strong>
    </td>
    <td align="center">
      <img src="docs/images/memory-sourcetree.png" alt="Sourcetree 内存占用：1.43 GB" width="400"><br/>
      <strong>1.43 GB</strong>
    </td>
  </tr>
</table>

### 核心能力对比：GitX vs. Sourcetree

| 对比维度 | GitX | Sourcetree |
| :--- | :--- | :--- |
| **内存占用** | **约 76–100+ MB**（实测 76 MB） | 同等场景下高达 **1.43 GB** |
| **界面与主题** | 现代毛玻璃视觉、悬浮菜单与确认弹窗、浅色/深色/系统主题、自定义仓库图标 | 传统桌面界面 |
| **变更列表与补丁** | IDEA 风格变更列表、不提交保护、按组独占提交、可折叠目录树与 Unified Patch 导出 | 仅传统暂存区 |
| **多窗口与标签** | 固定置顶标签、`⌃Tab` 秒切最近项目、拖拽撕离独立窗口、跨窗移入与双击标题栏最大化/还原 | 常规窗口标签页 |
| **Worktree 并行开发** | 可视化创建、父子层级展示、一键跳转占用分支、锁定/移动/移除/清理失效记录 | 命令行或受限 |
| **冲突解决** | 可视化逐块解决（当前/传入/双方/微调）、`diff3` 共同祖先、二进制与删改冲突处理 | 依赖外部工具 |
| **Diff 渲染性能** | AppKit `NSTableView` 虚拟化大文件 Diff、行内词级高亮、超大未跟踪文件快速截断预览 | 常规 Diff 视图 |
| **代码追溯与历史文件树** | 文件历史（`--follow` 跟踪重命名）、虚拟化 Git Blame（热度色带与前溯栈）、任意提交完整文件树与单文件恢复 | 基础日志与 Blame |
| **分支与版本对比** | 统一对比弹窗（分支/远程/标签/提交/贮藏/工作区）、`A..B`/`A...B`、`⌘` 双选内联对比与对比基准固定 | 基础两提交对比 |
| **数据统计洞察** | 全局与单仓库 52/53 周提交热力图、连续提交天数、近 12 周趋势、贡献者与热点文件排行 | 无内置统计看板 |
| **AI 提交信息** | 内置支持 Ollama 本地模型、OpenAI、DeepSeek 及自定义 OpenAI 兼容接口 | 无内置能力 |
| **实时刷新与更新** | 原生 `FSEvents` 分类监听（自动同步外部提交并保留选区）、GitHub Releases 自动更新与 SHA-256 校验 | 基础刷新与外部框架 |
| **Sourcetree 迁移** | 一键读取 `browser.plist` 导入已有仓库及文件夹分组 | — |
| **中英文双语** | 应用内实时切换简体中文 / English | 仅跟随系统 |

---

## 功能全景（现已覆盖的全部能力）

GitX 目前已完整覆盖 macOS 日常 Git 开发与协作的 **6 大核心模块**：

### 1. 仓库管理、多标签与多窗口
- **全局总览（`⌘1`）**：汇集全部仓库 KPI、迷你跨仓库热力图、状态筛选（全部 / 有改动 / 待推送 / 失效）、卡片网格 / 紧凑列表切换、一键全部 Fetch（`⇧⌘F`）与失效记录清理。
- **零成本迁移与组织**：一键导入 Sourcetree `browser.plist` 分组与仓库、批量扫描目录、URL 克隆、侧边栏拖拽分组、置顶仓库、自定义项目图标及 `⌘K` 全局快速切换。
- **HTTPS 身份验证** — 克隆、抓取、拉取和推送时优先使用已有的 Git 凭据助手。缺少凭据时，可在 GitX 中输入用户名和密码或个人访问令牌，并选择是否保存。
- **浏览器级多标签与多窗口**：固定置顶标签、`⌃Tab` 秒切最近访问、`⇧⌘[` / `⇧⌘]` 切换相邻标签、`⇧⌘W` 关闭当前标签、标签**拖拽撕离为新窗口**、**跨窗口拖入高亮提示**，以及双击侧边栏顶部/标签栏空白区平滑最大化与还原。
- **智能实时刷新（`FSEvents`）**：自动区分工作区文件变动与 `.git` 元数据变动（含共享工作树元数据），外部终端或 IDE 提交后自动同步并保留当前选区。

### 2. 文件变更、Changelists 与 AI 提交
- **逐行暂存与图片对比** — 在暂存区跨代码块选中多行，分别执行暂存、取消暂存或回滚。左右分栏可同步滚动，图片支持并排、卷帘和叠加对比。
- **IDEA 风格变更列表（Changelists）**：支持与传统**暂存区**一键切换；按任务建立带色标与备注的分组、独立展示**新增 / 未跟踪**分区、拖拽文件跨组归类、切换平铺与**可折叠目录树**。
- **不提交保护（Do Not Commit）**：保护本地调试配置不被误提交，自动记忆保护路径并在下次修改时自动归入保护组。
- **按组独占提交与补丁工作流**：右键分组「只提交此分组...」自动独占勾选、保存/恢复并预填分组草稿、自动聚焦输入框；支持按组或单文件**回滚**、**搁置/贮藏**及生成完整 **Unified Patch**（导出 `.patch` 或复制剪贴板，兼容未跟踪文件）。
- **提交范围** — 按组提交会写入所选文件的完整工作区内容。首次提交也会保留未选文件的暂存版本。如需只提交已暂存的修改，请切换到「暂存区」。
- **提交前筛选提醒（macOS，未发布）** — 筛选文件不会改变提交范围。文件状态页和历史页快捷提交会显示被筛选隐藏的待提交文件数。提交前可核对路径，或在「设置 → 通用」关闭二次确认，保留实时提示。
- **虚拟化 Diff 与 Hunk 级操作**：AppKit `NSTableView` 渲染大文件流畅不卡顿，支持行内词级高亮、超大未跟踪文件快速截断预览、`⌘C` 复制选中行，以及按代码块（Hunk）单独暂存/取消暂存/回滚。
- **提交与 AI 助手**：支持 `⌘Return` 快捷提交、Amend 修补上次提交、一键清空当前提交说明（不影响其他分组草稿）、提交后自动推送（本地与上游异名时弹窗确认推送目标）；内置 **AI 提交信息助手**（Ollama 本地 / OpenAI / DeepSeek / 自定义兼容接口，兼容代理网关 `body` 外壳），支持多套命名 AI 配置与动态 `/models` 模型列表拉取，一键生成规范的 Conventional Commits 提交说明。

### 3. 提交历史图谱、分支管理与 Worktree 并行开发
- **变基与恢复** — 用交互式变基调整提交顺序、修改说明、合并或删除提交。通过 Reflog 查看操作历史，从旧提交创建恢复分支。
- **分支栏宽度** — 拖动分支栏右侧的手柄调整宽度，双击恢复默认值。「文件状态」和「提交历史」共用同一宽度，每个仓库独立记忆。将鼠标悬停在分支名上即可查看全名。
- **提交历史布局（macOS & Windows）**：用「分支栏」右侧的三个按钮切换仅看提交图、上下分栏或仅看变更与 Diff。每个仓库独立记忆显示模式、上下分栏比例和文件列表宽度；支持从文件历史 / Blame / 版本对比跨视图定位提交并保留当前筛选，以及按住 `⌘`（macOS）/ `Ctrl`（Windows）点击两条提交快速对比。
- **可视化提交图谱（`⌥2`）**：拓扑多分支彩色曲线图谱、实时置顶的**工作区未提交改动（WIP）**行、分支范围与远程筛选、搜索定位，以及可折叠的**分支 / 工作树 / 贮藏 / 标签抽屉（`⌥⌘B`）**。
- **完整 Git 操作**：支持 Pull（默认合并 / `--rebase`）、Push（含 `--tags` 与 `--force-with-lease` 二次确认）、Fetch（自动 prune）、新建分支/标签、合并、清理已合并分支、Cherry-pick、Revert、Reset（Soft / Mixed / Hard）及仓库级局部身份与远端管理。
- **远程分支智能切换、统一新建分支与安全推送确认**：双击远程分支或点击「切换或跟踪」自动复用唯一本地跟踪分支或跳转占用工作树；统一「新建分支」弹窗支持当前分支 / 远程分支 / 指定提交三种来源，集成远程搜索、提交预览、仓库最近抓取时间、手动「刷新分支」与「创建前抓取此分支的最新提交」、可选跟踪、已有跟踪/同名分支列表、分支名与路径冲突实时校验及失败保留输入重试；右键菜单保留「基于远程分支新建并跟踪…」与「检出远程分支（分离 HEAD）」；本地与上游异名时推送前确认推送目标，不覆盖已有同名远端分支并保留原跟踪关系。
- **贮藏（Stash）预览**：保存时可选包含未跟踪文件（`-u`），点击即可预览 Diff，支持 Apply、Pop、Drop 及与工作区对比。
- **Git Worktree 多分支并行开发**：在独立目录同时检出并开发另一个分支（无需反复 Stash 或重复 clone）；侧边栏按**父子层级**收纳关联工作树，分支被占用时一键跳转，并支持锁定/解锁、移动、移除与清理失效记录（Prune）。

### 4. 可视化合并冲突解决
- **顶部进行中操作横幅**：实时显示合并（Merge）、变基（Rebase）、拣选（Cherry-pick）、回退（Revert）的剩余冲突数，支持一键跳转解决、继续完成或安全中止操作。
- **逐块可视化解决**：对每个文本冲突块提供**保留当前 / 采用传入 / 保留双方（顺序可选）/ 手动微调**，支持查看 `diff3` **共同祖先（Base）**、从磁盘重载、打开源文件及一键保存并标记已解决。
- **整文件冲突处理**：针对二进制文件冲突及删除/修改冲突提供清晰的整文件保留/删除决策。

### 5. 代码追溯、历史文件树与版本对比
- **文件历史（File History）**：查看任意已跟踪文件的完整演变记录（默认开启 `--follow` 跟踪重命名），支持按提交说明搜索、切换**本次差异 / 完整源码 / 与当前对比**、复制/导出及确认后**单文件恢复到此版本**（仅还原工作区，不破坏暂存区）。
- **Git Blame 逐行追溯**：虚拟化 `NSTableView` 渲染，带**提交新旧热度色带**、连续提交块合并、`WIP` 橙色标记、单击高亮同提交、全文搜索跳转与**追溯前一次修改 / 返回上一版本**多层回溯栈。
- **历史完整文件树**：在提交历史中一键切换**完整文件树**，无需切分支即可浏览任意历史提交的完整目录结构、搜索自动展开、查看文件大小、预览源码或与当前工作区对比、导出与单文件恢复。
- **分支与任意版本对比**：统一毛玻璃对比弹窗覆盖**本地/远程分支、标签、提交、贮藏与工作区**，支持实时搜索端点、`⇄` 交换方向、切换**直接对比（`A..B`）**与**分支增量（`A...B`）**、查看差异文件/差异提交与嵌套打开文件历史/Blame。
- **`⌘` 双选内联对比 & 对比基准**：在提交历史中按住 `⌘` 点选任意两条提交即可在下方直接展开内联对比；跨位置或跨类型对比可右键**设为对比基准（Base）**后再右键目标对比。

### 6. 数据统计洞察、双语与自动更新
- **贡献统计看板（`⌘2` / `⌥4`）**：单 `Canvas` 绘制的 52/53 周提交热力图（悬停/点击查看每日提交详情）、当前/最长连续提交天数、近 12 周提交趋势、项目投入占比、贡献者分布及高频修改热点文件排行。
- **中英文双语与偏好设置（`⌘,`）**：界面可跟随系统或固定为简体中文、英文。在「AI 助手 → 提交信息语言」中可单独指定提交语言，切换语言会保留自定义提示词。GitX 还会自动检测系统 `git` 路径与版本。
- **零依赖应用内自动更新**：直连 GitHub Releases，优先读取 `latest.json` 更新清单并支持 GitHub API 限流降级，支持启动静默检查、手动检查、跳过指定版本、Markdown 排版更新日志、实时下载进度、**SHA-256 校验**、清理隔离属性与原子替换重启（非可写路径自动安全降级为打开 `.dmg`）。

---

## 核心界面一览

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/dashboard.jpg" alt="全局总览仪表盘" width="100%"><br/>
      <strong>全局总览（<code>⌘1</code>）</strong><br/>
      <sub>多仓库 KPI、迷你热力图、状态筛选与一键 Fetch All</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/dark-mode.jpg" alt="深色毛玻璃模式" width="100%"><br/>
      <strong>深色毛玻璃模式（<code>⇧⌘D</code>）</strong><br/>
      <sub>原生浅色 / 深色 / 跟随系统主题与提交图谱 Diff</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/changes-changelists.jpg" alt="变更列表与不提交保护" width="100%"><br/>
      <strong>变更列表与不提交保护（<code>⌥1</code>）</strong><br/>
      <sub>IDEA 风格分组、防误提交锁保护与 AI 生成提交信息</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/conflict-resolver.jpg" alt="可视化冲突解决器" width="100%"><br/>
      <strong>可视化冲突解决</strong><br/>
      <sub>逐块保留当前/传入/双方/微调，支持 <code>diff3</code> 共同祖先</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/branch-compare.jpg" alt="分支与任意版本对比" width="100%"><br/>
      <strong>分支与任意版本对比</strong><br/>
      <sub>搜索式端点切换、<code>⇄</code> 换向与 <code>A..B</code> / <code>A...B</code> 模式</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/commit-compare.jpg" alt="双提交内联对比" width="100%"><br/>
      <strong>提交历史 <code>⌘</code> 双选内联对比</strong><br/>
      <sub>按住 <code>⌘</code> 点选任意两条提交，下方即时展开差异</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/file-history.jpg" alt="文件历史检视弹窗" width="100%"><br/>
      <strong>文件历史 &amp; Git Blame 追溯</strong><br/>
      <sub><code>--follow</code> 跟踪重命名、热度色带、回溯栈与安全恢复</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/historical-file-tree.jpg" alt="历史完整文件树浏览器" width="100%"><br/>
      <strong>历史完整文件树浏览器</strong><br/>
      <sub>无需切分支，浏览任意历史提交的完整目录与单文件恢复</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/guide/worktrees-view.jpg" alt="Worktree 工作树管理" width="100%"><br/>
      <strong>Worktree 多分支并行开发（<code>⌥3</code>）</strong><br/>
      <sub>父子层级收纳、一键跳转与锁定/移动/清理失效</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/guide/stats-dashboard.jpg" alt="全局提交统计与年度热力图" width="100%"><br/>
      <strong>数据统计与年度热力图（<code>⌘2</code>）</strong><br/>
      <sub>52 周贡献热力图、连续天数、12 周趋势与热点文件排行</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center" valign="top">
      <img src="docs/images/guide/branch-track.jpg" alt="跟踪远程分支" width="100%"><br/>
      <strong>跟踪远程分支</strong><br/>
      <sub>确认起点提交、本地分支名和跟踪选项</sub>
    </td>
    <td width="50%" align="center" valign="top">
      <img src="docs/images/guide/branch-push.jpg" alt="选择推送目标" width="100%"><br/>
      <strong>选择推送目标</strong><br/>
      <sub>本地与上游异名时，选择更新上游或新建同名分支</sub>
    </td>
  </tr>
</table>

<p align="center">
  <strong>想要手把手操作教程？</strong> 👉 打开 <a href="docs/USER_GUIDE.md"><strong>《GitX 使用字典》（完整图文操作手册）</strong></a><br/>
  <sub>按场景查找操作步骤和快捷键，或直接查看 <a href="docs/USER_GUIDE.md#history-layout">提交历史三种布局对照图</a>。</sub>
</p>

---

## 常用快捷键

| 快捷键 | 功能 |
| :--- | :--- |
| `⌘K` | 快速切换仓库 |
| `⌃Tab` | 切换上一个最近访问的仓库 |
| `⇧⌘[` / `⇧⌘]` | 上一个 / 下一个活跃标签 |
| `⇧⌘W` | 关闭当前仓库标签 |
| `⌘1` / `⌘2` | 全局总览 / 数据统计 |
| `⌥1` / `⌥2` / `⌥3` / `⌥4` | 文件状态 / 提交历史 / 分支贮藏 / 仓库统计 |
| `⌘Return` | 提交代码（或修补提交 / 提交并推送） |
| 双击提交行 | 从仅显示提交图切回上下分栏 |
| 双击历史分隔条 | 恢复该分隔条的默认位置 |
| `⌘ + 点击提交` | 在提交历史中双选任意两条提交进行内联对比 |
| `⌘C` | 在 Diff 视图中复制选中代码行 |
| `Esc` | 关闭当前弹窗（快速切换、文件历史、Blame、版本对比等） |
| `⌘\` | 显示 / 隐藏侧边栏 |
| `⌥⌘B` | 显示 / 隐藏分支栏 |
| `⇧⌘D` | 切换深色 / 浅色模式 |
| `⌘N` | 新建窗口 |
| `⇧⌘O` | 添加本地仓库 |
| `⇧⌘N` | 从 URL 克隆仓库 |
| `⌘R` | 刷新所有仓库状态 |
| `⇧⌘F` | 一键全部 Fetch |
| `⌘,` | 打开设置 |

> 完整的快捷键与鼠标手势总表（含生效范围与引入版本）请查阅 [docs/USER_GUIDE.md](docs/USER_GUIDE.md#二全部快捷键与鼠标手势总表)。

---

## 运行环境与安装

### 环境要求

- **macOS 15.5** 及以上版本（支持 Apple Silicon 与 Intel 架构）
- 系统已安装 `git`（随 Xcode Command Line Tools 自动提供）
- **Xcode 16+**（仅在从源码编译时需要）

### 方式一：下载安装包（推荐）

1. 前往 [GitHub Releases](https://github.com/zcnovice/GitX/releases) 按你的 Mac 芯片架构下载对应的 `.dmg`：
   - **Apple Silicon（M 系列芯片）**：`GitX-v*-arm64.dmg`（`v0.2.0` 为 `GitX-v0.2.0.dmg`）或 `GitX-v*-universal.dmg`
   - **Intel（`x86_64` 芯片）**：`GitX-v*-x86_64.dmg`（`v0.2.0` 为 `GitX-v0.2.0-x86_64.dmg`）或 `GitX-v*-universal.dmg`
2. 打开 `.dmg`，将 **GitX.app** 拖入 `/Applications`（应用程序）目录。
3. 由于开源安装包可能未经过苹果开发者账号公证（Notarization），首次打开若系统提示“无法验证开发者”或“应用已损坏”，在终端执行以下命令解除隔离属性即可正常打开：

```bash
xattr -cr /Applications/GitX.app
```

4. 如需验证已安装应用的实际芯片架构，可执行：

```bash
lipo -info /Applications/GitX.app/Contents/MacOS/GitX
```

输出为 `arm64`（Apple Silicon）、`x86_64`（Intel）或 `x86_64 arm64`（Universal 通用包）。

5. 安装到 `/Applications` 后，后续新版本可直接在应用内通过 **GitX → 检查更新...** 或 **设置 → 软件更新** 一键检查、校验（SHA-256）并自动更新重启。

> **旧版升级提示**：若当前使用的是 `v0.1.2` 或 `v0.1.3`，建议先保存工作并完全退出 GitX，再将新 `.dmg` 中的 `GitX.app` 拖入「应用程序」完成升级，详情见 [CHANGELOG.md](CHANGELOG.md#014---2026-12-23)。

### 方式二：从源码编译运行

```bash
git clone https://github.com/zcnovice/GitX.git
cd GitX
open GitX/GitX.xcodeproj
```

在 Xcode 中选择 **GitX** Scheme，按 `⌘R` 编译并运行。

也可以通过命令行运行单元与集成测试：

```bash
xcodebuild test -project GitX/GitX.xcodeproj -scheme GitX -destination 'platform=macOS' -only-testing:GitXTests
```

> **关于 App Sandbox**：GitX 有意关闭了 App Sandbox，以便直接调用系统 `git`、读取 `~/.ssh` 与 `~/.gitconfig` 并完整执行仓库 Git Hooks。

---

## 目录结构

```text
GitX/
├── GitX/
│   ├── Assets.xcassets/       # 应用图标 AppIcon 与强调色
│   ├── DesignSystem/          # Theme、GlassContextMenu（毛玻璃悬浮菜单）、GlassConfirmSheet（确认弹窗）
│   ├── Models/                # AppSettings、ChangeList、ContributionStats、GitBranch、GitCommit、GitCompare、GitDiff、
│   │                          # GitConflict、GitFileChange、GitFileInspection、GitWorktree、Repository
│   ├── Services/              # GitRunner、GitService、BranchOperations、BranchPush、AppUpdateService、DiffParser、
│   │                          # CommitGraphLayout、DirectoryWatcher、StatsService、AICommitService、SourcetreeImporter、
│   │                          # RepoStorePersistence、RepoIconCache、Localization
│   ├── State/                 # AppStore、WindowSession、RepositoryWorkspaceModel
│   ├── Views/
│   │   ├── Dashboard/         # GlobalDashboardView（全局总览）
│   │   ├── Settings/          # SettingsView（设置窗口与软件更新卡片）
│   │   ├── Sheets/            # 新建分支、推送目标确认、已有跟踪分支、版本对比、文件检视（历史/Blame）、工作树管理、变更列表、自动更新、克隆、扫描、快速切换、Sourcetree 导入等弹窗
│   │   ├── Sidebar/           # SidebarView（分组侧边栏与新版本徽标）
│   │   ├── Stats/             # ContributionHeatmapView、StatsDashboardView（统计与热力图）
│   │   ├── Workspace/         # 活跃标签栏、分支贮藏、文件状态/变更列表、Diff、Blame、历史源码预览、冲突解决、提交历史、分支抽屉与工作区主视图
│   │   ├── MainView.swift
│   │   └── WindowTitlebarInteraction.swift
│   ├── ContentView.swift
│   ├── GitX.entitlements
│   └── GitXApp.swift
├── GitXTests/                 # 单元与端到端集成测试
├── GitXUITests/               # UI 测试
└── GitX.xcodeproj
```

---

## 版本演进与相关文档

| 版本 | 核心亮点 |
| :--- | :--- |
| **[v0.2.2](CHANGELOG.md#022---2026-12-27)** | 双端新增[左右分栏 Diff](docs/USER_GUIDE.md#diff-side-by-side)、逐行暂存、图片对比、Reflog 恢复和交互式变基。改进 HTTPS 登录和按组提交，支持按仓库记忆分支栏宽度、独立设置 AI 提交语言。 |
| **[v0.2.1](CHANGELOG.md#021---2026-12-25)** | 双端支持[提交历史三种布局](docs/USER_GUIDE.md#history-layout)、分仓库记忆布局、保留筛选并定位提交、双提交快捷对比、远程分支智能跟踪与统一新建分支、异名上游安全推送确认及 `latest.json` 更新清单；macOS 统一工作区卡片样式与滚动条/提交图留白；Windows 对齐毛玻璃浮起阴影、柔和边框与环境光画布、修复标题栏拖拽与双击最大化，并新增更新弹窗 Markdown 排版、DPAPI 密钥加密、内存与启动优化、分支/标签徽章与分页、行内勾选暂存/Amend/提交后推送、宽屏双栏追溯与冲突解决器、窗口会话记忆及简体中文安装向导。 |
| **[v0.2.0](CHANGELOG.md#020---2026-12-24)** | 双端适配多套命名 AI 配置与动态模型拉取、错误脱敏、自动识别本机编辑器与终端、一键清空提交说明，以及 macOS 全局统一毛玻璃菜单 |
| **[v0.1.6](CHANGELOG.md#016---2026-12-24)** | Windows 客户端（WinUI 3）视觉与交互全面对齐 macOS：贝塞尔提交图、双栏版本对比、可折叠变更列表与完整右键菜单、卡片式工作树/克隆弹窗、勾选式批量导入、双标签设置中心与自动更新修复 |
| **[v0.1.5](CHANGELOG.md#015---2026-12-23)** | 新增统一分支/版本对比、`⌘` 双选内联对比、对比基准固定、文件历史（`--follow`）、虚拟化 Git Blame 与历史完整文件树 |
| **[v0.1.4](CHANGELOG.md#014---2026-12-23)** | 更新弹窗支持 Markdown 排版渲染，加固跨版本升级与重启恢复流程 |
| **[v0.1.3](CHANGELOG.md#013---2026-12-23)** | 新增 Git Worktree 管理、可视化冲突解决器（支持 `diff3`）、进行中操作横幅与 Universal 双架构发布 |
| **[v0.1.2](CHANGELOG.md#012---2026-12-22)** | 新增 IDEA 风格变更列表与不提交保护、Unified Patch 导出、GitHub Releases 自动更新与毛玻璃悬浮菜单 |
| **[v0.1.1](CHANGELOG.md#011---2026-12-22)** | 新增 `FSEvents` 智能分类实时刷新、自定义项目图标、中英文双语实时切换与毛玻璃设置窗口 |
| **[v0.1.0](CHANGELOG.md#010---2026-12-22)** | 首个正式版本：毛玻璃原生架构、多标签多窗口、提交图谱、虚拟化 Diff、热力图统计与 AI 提交助手 |

- [Windows 客户端说明 (GitX.Windows/README.md)](GitX.Windows/README.md) — 了解 Windows x64（WinUI 3 + Swift 桥接）客户端功能、构建与联合发版流程。
- [完整中文使用手册（docs/USER_GUIDE.md）](docs/USER_GUIDE.md) — 图文版使用字典，覆盖 `v0.1.0`～`v0.2.2` 全部功能、开发版本与快捷键。
- [更新日志 (CHANGELOG.md)](CHANGELOG.md) — 查看每个版本的完整变更记录。
- [贡献指南 (CONTRIBUTING.md)](CONTRIBUTING.md) — 了解构建步骤、提交规范与 PR 检查清单。

## 开源协议

本项目基于 **MIT License** 开源，版权所有 © 2026 zcnovice。完整条款请参阅 [LICENSE](LICENSE)。

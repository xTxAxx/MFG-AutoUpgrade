# AGENTS.md — MFG AutoUpgrade 维护指南

给在本仓库工作的 AI agent 和维护者看的。改代码前先读完第 1 节红线，再查对应章节。

## 1. 硬性约束（不要打破）

- **技术栈**：C# **7.3**（不能写 C# 8+ 语法：`using var`、switch 表达式、`??=`、target-typed `new`、record、范围/索引等都不行）、`net48`、WPF、x64、**单文件 exe、无第三方运行时依赖**。不要引入 NuGet 包（当前只有构建期 `Microsoft.NETFramework.ReferenceAssemblies.net48`）。JSON 用仓库自带的 `Core/Json.cs`，不要换成 Newtonsoft / System.Text.Json。
- **只允许写入这些位置**：
  - 目标的 `PluginDir`（MFG Unlocker `.asi`）；
  - 目标的 `CustomDir`（dlssg-to-xefg / XeFG-ACO provider 文件夹）；
  - 目标的 OptiScaler 本体 `OptiBinaryPath`（仅"配套 OptiScaler"功能）；
  - 程序自己的 data 目录（见第 5 节）。
- **涉及 `OptiScaler.ini`**：默认不读取、信任或修改它；新增需要读取或修改 `OptiScaler.ini` 的功能前必须先询问用户并取得明确同意（已获同意的一项：在覆盖安装确认弹窗勾选“如果当前 OptiScaler.ini 中使用了上述插件，更新为同插件新安装版本。”时，读取 `OptiScaler.ini` 并把被替换旧插件的名称引用改为新装插件名称；还原流程仍不碰它）。**绝不**修改 `library.json`、`amd-presr-install.txt`、其他插件（如 `CameraFilters.asi`、`OptiPatcher.asi`）、无关 provider 目录、MFG Unlocker 运行目录、游戏安装记录。
- **只操作已通过 RedOtter 以 `installMode=optiscaler` 安装的目标**；其他游戏只允许只读展示原因。
- **仅 AMD**：不安装 RTX 专属文件。MFG Unlocker 的 zip 里只提取 `MFGUnlocker.dll`，其余文件（含 RTX 专用说明/文件）一律不落地。
- **本机不编译、不测试**：用户环境没有构建/测试工具链。不要运行 `dotnet build` / `msbuild` / 测试程序；唯一验证途径是在 GitHub 上手动触发 Actions（第二节）。改完要如实说明"未编译，需要触发 Actions 验证"。
- **不要擅自 push、打 tag、改版本号**；发布由用户控制。
- 不要提交 `release/`、`log/`、`data/`、`.workbuddy/`（后三个已在 `.gitignore`，`release/` 和 `log/` 是本地未跟踪产物）。

## 2. 构建、测试与 CI

仓库根目录，两个工作流均为**手动触发**（`workflow_dispatch`）：

| 工作流 | 文件 | 做什么 |
| --- | --- | --- |
| build | `.github/workflows/build.yml` | `test` job：`dotnet run --project tests\MFG-AutoUpgrade.Tests\MFG-AutoUpgrade.Tests.csproj -c Release`；`build` job：`msbuild src\MFG-AutoUpgrade\MFG-AutoUpgrade.csproj /restore /p:Configuration=Release`，读取根目录 `VERSION` 校验格式，上传 artifact `MFG-AutoUpgrade-v<VERSION>`（直接上传 `artifact/` 下的 `MFG-AutoUpgrade/` 文件夹，下载得到的 zip 内即 `MFG-AutoUpgrade.exe`、`README.md`、`LICENSE`、`NOTICE.md`，不再二次套 zip；要求 `bin\Release` 下无 `.exe.config` / `.pdb`，并校验 exe 的 ProductVersion 与 `VERSION` 一致）。 |
| release | `.github/workflows/release.yml` | 输入只有 `prerelease`；版本号来自根目录 `VERSION`，校验为 `x.y.z` 且 tag `v<version>` 不存在；直接 `msbuild ... /p:Configuration=Release`（csproj 自己从 `VERSION` 取版本）；生成 GitHub Release 并上传 `MFG-AutoUpgrade-v<version>.zip`（由 `dist\` 下的 zip 作为 Release 附件，压缩包内为 `MFG-AutoUpgrade/` 下的 `MFG-AutoUpgrade.exe`、`README.md`、`LICENSE`、`NOTICE.md`）；actions artifact 名 `MFG-AutoUpgrade-v<version>`，直接上传 `artifact/` 下的 `MFG-AutoUpgrade/` 文件夹（下载即单层 zip，不再套内层 zip）。 |

项目文件要点：

- `src/MFG-AutoUpgrade/MFG-AutoUpgrade.csproj`：SDK 风格，`OutputType=WinExe`、`net48`、`UseWPF`、`LangVersion 7.3`、`PlatformTarget x64`、`DebugType none`、`GenerateSupportedRuntime false`、`AppendTargetFrameworkToOutputPath false`。额外引用 `System.Web` 是 WPF markup 编译（dotnet/wpf#2648）的变通，不要删。
- `tests/MFG-AutoUpgrade.Tests/MFG-AutoUpgrade.Tests.csproj` 通过 `<Compile Include="..\..\src\MFG-AutoUpgrade\Core\**\*.cs" />` 直接编译全部 Core 源码。推论：
  - **`Core/` 下任何文件都不能引用 WPF / `System.Windows`**；新加的 Core 文件会自动进入测试编译；
  - `Views/`、`Themes/`、`App.xaml*` 不在测试范围内，WPF 相关编译错误只能靠 CI 的 build job 发现。

## 3. 架构地图

```
src/MFG-AutoUpgrade/
  App.xaml(.cs)                启动装配（路径→日志→i18n→设置→状态→服务→主题→MainWindow）
  Core/                        纯逻辑，无 WPF 依赖，被测试项目 glob 编译
    Json.cs                    自写 JSON 解析/序列化
    AppPaths.cs                AppPaths.Resolve（数据目录回退）+ AppLogger（logs/app.log）
    SettingsStore.cs           settings.json 读写、字段归一化、损坏备份
    StateStore.cs              state.json 读写（目标记录、组件记录、官方快照、已知配套摘要）
    I18n.cs                    语言表（JSON）、T(key,args)、Detect
    Components.cs              ComponentKeys / ComponentCatalog（4 个组件的仓库、tag 过滤、资产选择）/ ComponentNaming（识别规则与命名）
    Targets.cs                 RedOtterValidator、LibraryReader、InstallRecord、TargetResolver（ResolveRedOtter / ResolveGame）
    TargetInspector.cs         只读扫描：MFG 安装、provider 目录、OptiScaler 本体分类
    Installer.cs               BuildPlan（只读规划与冲突）/ ExecuteAsync（下载→解压→原子写入→记录）
    RestoreService.cs          BuildPlan / Execute 还原
    GitHubClient.cs            releases 拉取（每仓库仅最新一页 30 条）、限流冷却、重试、代理模式、下载缓存与 sha256 校验
    ReleaseCache.cs            cache/releases/<owner>__<repo>.json
    ProcessDetector.cs         目标目录下是否有进程在运行
    ZipUtil.cs                 安全解压（防 zip slip、上限 200MB/条目 2000 个）
    FileSystemUtil.cs          sha256、原子替换、IsSafeFileName、CanWriteDirectory、不跟链接的递归删除等
    PeUtil.cs                  MZ / x64 PE 校验、文件版本号
    AdminHelper.cs             管理员判断、UAC 重启
    ErrorKeys.cs               异常 → i18n key 映射
    IniReferences.cs           覆盖安装后更新 OptiScaler.ini 中旧插件名称引用（仅确认弹窗开关触发）
    ExternalLinks.cs           项目 / RedOtter / 各仓库 URL，打开链接与文件夹
  Themes/
    Theme.cs                   4 套配色 + auto + Mica + NativeFrame（DWM 深色标题栏/圆角）
    Controls.xaml              控件样式（全部颜色取自 Theme* 资源）
  Views/
    AppServices.cs             AppServices 服务容器、UiAttach（矢量图标附加属性）、Loc（i18n 绑定源）、ComboEntry
    MainWindow.xaml(.cs)       主界面：侧栏（RedOtter 卡片+游戏库）与详情区（全部动态生成）
    Dialogs.cs                 自绘对话框：消息/确认/UAC/游戏运行中/冲突/还原/结果
    FilePicker.cs              RedOtterPicker（选 RedOtter.exe）、LibraryFilePicker（选 library.json）
    SettingsDialog.cs          设置对话框（草稿 + 实时预览）
  i18n/zh-CN.json, en-US.json  嵌入式语言资源
tests/MFG-AutoUpgrade.Tests/Program.cs    16 个沙盒/集成测试
```

## 4. 核心概念与不变量

### 4.1 目标（InstallTarget）

- 两种 `Kind`：`redotter`、`game`。
- `Key`：`redotter:<规范化小写路径>`；游戏为 `game:<InternalKey>`，其中 `InternalKey` 是 `library.json` 的 `id`（缺失时 `game:<序号>:<短哈希>` 或 `path-<短哈希>`）。
- RedOtter 目录：`PluginDir=OptiScaler\plugins`、`CustomDir=OptiScaler\custom`、`OptiBinaryPath=OptiScaler.dll`；有效性要求同时存在 `RedOtter.exe`、`Setup.ps1`、`OptiScaler.dll`（`RedOtterValidator.RequiredFiles`）。
- 游戏解析（`TargetResolver.ResolveGame`）：
  - 游戏根取自 `library.json` 的 `root`（缺省回退 `exe` 所在目录）；
  - 若根下没有 `amd-presr-install.txt`，但 `exe` 所在目录有（Unreal 类游戏 exe 在子目录），则改用 exe 目录作为游戏根；
  - `amd-presr-install.txt` 为 `key=value` 文本（忽略 BOM、key 大小写不敏感）。`installMode` 必须为 `optiscaler` 才 `Eligible`，否则状态 `no-record`（缺记录）/ `inapplicable`（其他模式）/ `missing-root`；
  - `proxy=` 只取文件名并做安全校验，`OptiBinaryPath=游戏根\proxy`；缺失或文件不存在时状态为 `incomplete`（仍可装插件，但不能装配套 OptiScaler，且还原不处理本体）；
  - `pluginDir=` 可为相对或绝对，但必须位于游戏根内且不是文件，否则回退默认 `OptiScaler\plugins`；`CustomDir` 固定 `OptiScaler\custom`。
- 默认游戏库路径 `%LOCALAPPDATA%\OptScalerNR\Launcher\library.json`（可在设置里覆盖）。字段：`id`、`name`、`source`、`root`、`exe`、`installed`。

### 4.2 组件目录（`ComponentCatalog` / `ComponentKeys`）

| key | 上游仓库 | 资产选择规则 | 写入位置 / 名称 |
| --- | --- | --- | --- |
| `mfg-unlocker` | `dashdogy/MFG-Unlocker` | 首选 `MFGUnlocker-<tag>.zip`，否则第一个不含 `-rollback` 的 `.zip` | zip 内取 `MFGUnlocker.dll`（校验为 x64 PE）→ `PluginDir\MFGUnlocker-<tag>.asi` |
| `dlssg-to-xefg` | `FakeMichau/dlssg-to-xefg` | `build-N` 时 `dlssg-to-xefg-N.zip`，否则首个非 rollback 的 `.zip` | `CustomDir\dlssg-to-xefg-N-by-FakeMichau\dlssg\dlssg_to_xefg_intel_is_better.dll`（含包内其他文件，统一放进 `dlssg\` 层级） |
| `xefg-aco` | `Overclockers/XeFG-Native-ACO` | 依次尝试 `XeFG-ACO-<tag>-x64.zip`、`dlssg-to-xefg-aco-unified-x64.zip`，否则首个非 rollback 的 `.zip` | `CustomDir\<资产名去 .zip>-by-Overclockers\dlssg\...`；unified 包的目录名固定为 `dlssg-to-xefg-aco-unified-x64-by-Overclockers`（识别时映射 tag `v4-preview`） |
| `opti-companion` | `dashdogy/OptiScaler` | **只接受 tag 以 `mfgunlocker-v` 开头**（`IsCompanionTag`）；资产名必须是 `OptiScaler.dll` | 直接替换目标本体 `OptiBinaryPath`（保持原文件名，如游戏的 `winmm.dll`） |

- 识别规则（`ComponentNaming`）：MFG 文件 = `PluginDir` 顶层以 `MFGUnlocker` 开头、`.asi` 结尾；版本化文件正则 `^MFGUnlocker-(.+)\.asi$`，其余为"手动/未知版本"。provider 目录 = `CustomDir` 直接子目录：目录名匹配已知正则，或包含 `dlssg\dlssg_to_xefg_intel_is_better.dll` 的算手动 provider；无关目录忽略。已知目录模式：`^dlssg-to-xefg-(\d+)-by-FakeMichau$`、`^XeFG-ACO-(.+)-x64-by-Overclockers$`、固定名 `dlssg-to-xefg-aco-unified-x64-by-Overclockers`。
- 所有 tag / 资产名 / 目标文件名都要过 `FileSystemUtil.IsSafeFileName`，否则 `error.asset.unsafeName`。
- 配套 OptiScaler 与 MFG Unlocker 的对应关系仅为界面提示：建议 `mfgunlocker-<MFG tag>`；`mfgunlocker-v1.7.0/1.7.1/1.7.2` 额外提示已弃用。
- Release 列表按 `PublishedAt` 倒序；`FilterReleases` 丢弃 Draft、对配套只保留 `mfgunlocker-v*`；Prerelease 保留并在下拉中标注。

### 4.3 安装规划与冲突（`Installer.BuildPlan` / `ExecuteAsync`）

- **规划阶段完全不写盘**，只产生 `InstallPlan`：
  - 每个选中组件生成 `PlannedComponent`；任何 `ErrorKey` 都会阻断整个计划；
  - `Action=skip-same`：MFG 目标 `.asi` 已存在且是唯一 MFG 文件；provider 目标目录已含 provider DLL；配套 OptiScaler 当前 sha256 等于资产 digest；
  - 冲突（`ConflictItem`）：
    - 版本化旧 MFG `.asi` / 同名或旧命名 provider 目录 / 配套本体替换（`replace-binary`）：`Optional=false`，必须确认删除；
    - 手动/未知版本 MFG（如 `MFGUnlocker.asi`）与手动 provider 目录：`Optional=true`、`CheckedByDefault=false`；
  - 全部 `skip-same` → `error.install.nothingToDo`；
  - 游戏目标（仅 `Kind=="game"`）检查 `ProcessDetector.FindProcessesUnder(root)` 有进程 → `error.gameRunning`；
  - 对每个将写入的目录做 `CanWriteDirectory` 探测失败 → `error.permission.denied`。
- **确认阶段**：`Dialogs.ShowConflictDialog` 返回用户勾选要删除的路径集合（`null` 表示取消，什么都不写）。可选冲突未勾选时先弹二次确认（`dialog.conflict.kept*`）。`ExecuteAsync` 会强校验：非可选冲突路径必须出现在 `approved` 里，未 approve 的可选冲突保留不动。
- **执行阶段**（`ExecuteAsync` 串行逐组件）：
  1. 游戏目标再次检查进程；
  2. `GitHubClient.EnsureAssetAsync` 下载到 `cache/downloads/<owner>/<repo>/<sanitizedTag>/<asset>`，校验 size 与 `digest.sha256`（不匹配删除临时文件并报错，不信任缓存）；
  3. 解压用 `ZipUtil`（防路径穿越、条目/大小上限），MFG 只取 `MFGUnlocker.dll` 并校验 x64 PE；provider 先解到 `CustomDir\.<名>.stage-<guid>` 再原子 `Directory.Move`；MFG 先写 `.stage-` 临时文件再 `File.Move`；
  4. 删除已确认的冲突项后再落最终文件/目录；失败时清理临时文件；
  5. 写 `state.json` 的组件记录（`tag`、`asset`、`file`/`folder`、`sha256`、`installedAt`）。
- 安装进度通过 `Progress<InstallProgress>`（`download`/`extract`/`write` 三个阶段）回报给界面。

### 4.4 配套 OptiScaler 与官方原版备份

- 替换前先用 `TargetInspector` 的 `BinaryInfo.Kind` 判断当前本体：
  - `companion`：sha256 命中已知配套摘要（当前 release 资产 digest、`state.KnownCompanionDigests`、任意 target 组件记录的配套 sha256）；
  - `official`：命中该目标 `OfficialSnapshot.Sha256`，或 RedOtter 快照目录存在 `data\official\redotter\<sha>\OptiScaler.dll`，或 sha256 出现在 RedOtter 目录 `SHA256SUMS.txt` 中 `OptiScaler.dll` 那一行（按文件 mtime 缓存）；
  - 否则 `unknown`；文件不存在 `missing`。
- 仅当当前本体**不是 companion**（scan 结果为 companion 或 sha 命中已知配套都算 companion）时才备份：
  - 若该 target 已有可用快照记录（sha 匹配且快照文件存在）直接复用；
  - 否则复制到 `data\official\redotter\<sha>\OptiScaler.dll`（RedOtter 目标）或 `data\official\games\<sanitized gameKey>\<sha 前 12 位>\<proxy 文件名>`（游戏目标），复制后校验 sha 写入 `OfficialSnapshot`。
- 写入本体：临时文件 `.stage-` → `FileSystemUtil.AtomicReplace`；记录组件并把 `sha256` 写入 `KnownCompanionDigests[tag]`。若当前 sha 已等于下载 sha，只补记录不重写。
- **官方快照永远不删除**（还原后也保留，便于再次还原）。

### 4.5 还原（`RestoreService`）

- `BuildPlan` 生成可删除项（扫描到的 MFG `.asi` 与 provider 目录）和本体动作 `BinaryAction`：
  - `skip-missing`（没有本体文件）/ `skip-official`（已是官方原版，不碰本体）；
  - `restore-snapshot`（companion 且有快照）→ `copy-from-redotter`（companion 无快照，且 RedOtter 目录的 OptiScaler.dll 为 official，复制其内容、保留游戏代理文件名）→ `no-snapshot`（找不到来源，本体不动）；
  - `skip-unknown`（无法判定；有快照时 `OfferOptionalSnapshot=true`，让用户在对话框里手动勾选用快照覆盖）。
  - 游戏目标运行中 → `error.gameRunning`。
- `Execute`：先按动作原子还原本体（`CopyFileAtomic` 到 `TargetBinaryPath`），再删除用户勾选的项，最后清空该 target 的 `Components`（保留 `OfficialSnapshot`）。不碰 `OptiScaler.ini`、无关插件和安装记录。

## 5. 数据目录与文件

- `AppPaths.Resolve`：默认 `<exe 目录>\data\`；若不可写（写探针失败）回退 `%LOCALAPPDATA%\MFG-AutoUpgrade\data\` 并置 `UsedFallback=true`。
- 布局：
  - `settings.json`：`language`（`auto|zh-CN|en-US`）、`theme`（`auto|light|dark|classic|midnight`）、`redOtterDir`、`libraryPath`、`proxyMode`（`direct|system|manual`）、`manualProxy`（默认 `http://127.0.0.1:7890`）、`autoCheckUpdates`（默认 `true`，启动时是否自动检测本软件更新；插件版本列表启动时只用本地缓存，仅在完全没有缓存时拉取一次）、`window{left,top,width,height,maximized}`。
  - `state.json`：`schema=1`；`targets{key:{kind,gameRoot,proxy,components{compKey:{tag,asset,file,folder,target,sha256,installedAt}},officialSnapshot:{relativePath,sha256}}}`；`knownCompanionDigests{tag:sha256}`。
  - `official/`：官方原版快照（路径见 4.4）。
  - `cache/releases/<owner>__<repo>.json`：release 列表缓存（`fetchedAt` + `releases[]`）。
  - `cache/downloads/<owner>/<repo>/<sanitizedTag>/<asset>`：下载缓存（设置里的"清理下载缓存"只清这里，不动 releases 缓存）。
  - `cache/stage/`：MFG `.dll` 的临时解压位置。
  - `logs/app.log`：追加式日志（日志写入失败不得影响程序）。
- 所有 JSON 用 UTF-8 无 BOM、原子写（临时文件 + 替换）；`settings.json` / `state.json` 损坏时备份为 `*.corrupt-yyyyMMddHHmmss` 并按默认值重建。

## 6. 关键流程（追代码时看这里）

1. **启动**（`App.OnStartup`）：`AppPaths.Resolve` → `AppLogger` → 读取嵌入资源 `MFG.AutoUpgrade.i18n.<culture>.json`（`BuiltInCultures` 定义内置语言）→ `SettingsStore.Load` → `I18n.SetLanguage` → `StateStore` → `AppServices`（`RebuildHttp()`）→ `Theme.Resources` 加入 Application.Resources + `Theme.Apply(settings.Theme)` → `MainWindow`。UI 线程未处理异常会写日志并弹 `error.unexpected`。
2. **主窗口刷新**（`MainWindow.xaml.cs`）：`Loaded` → `LoadCachedReleases()`（读 releases 缓存）→ `RefreshLocalAsync()`（后台 `ComputeLocal`：校验 RedOtter、读 library、解析每个游戏、检查运行状态、对当前目标 `TargetInspector.Scan`）→ `ApplySnapshot` → `RenderAll()`（`UpdateRedOtterCard` / `RenderGameList` / `RenderDetails` / `UpdateFooter`；详情区每次清空重建）→ 并行发起的 `LoadReleasesAsync()` 顺序拉 4 个仓库并 `ReleaseCache.Save`，失败记入 `_releaseErrors` 并在安装卡片顶部提示"已使用本地缓存"，本轮结束再刷新一次。
   - 详情渲染：RedOtter 无效 → 仅警告框；游戏不可用 → 基本信息 + 原因警告；可用 → 安装卡片（按钮行含"安装所选"与"移除与还原"）+ 信息卡片 + 状态卡片。
   - 勾选状态与所选版本存在内存字典（键 `target.Key|componentKey`），不持久化；插件默认勾选，配套 OptiScaler 默认不勾选。
3. **安装流程**：`OnInstallClick` → `RefreshLocalSilentAsync` → `new Installer(...).BuildPlan` → 按 `BlockKey` 弹对应提示（`error.gameRunning` 可"刷新后重试"；`error.permission.denied` 走 `HandlePermissionPrompt`：非管理员可 UAC 重启，已管理员直接报错）→ 冲突对话框 → `RunInstallAsync`（`Task.Run(ExecuteAsync)`，`Progress<InstallProgress>` 更新进度条）→ 结果对话框 → `RefreshLocalAsync`。
4. **还原流程**：`OnRestoreClick` → `BuildPlan` → 无可做项时按 `BinaryAction` 提示 → `ShowRestoreDialog` → `Task.Run(Execute)` → 结果对话框 → 刷新。
5. **设置**（`SettingsDialog`）：复制一份草稿修改；语言/主题即时预览；取消或关闭时 `RestorePreview()` 恢复原值；保存后写 `settings.json`、`RebuildHttp()`，主窗口重新本地化并刷新。
6. **网络**（`GitHubClient`）：`direct` 关闭代理、`system` 用系统默认、`manual` 用 `WebProxy(manualProxy)`；`MaxAttempts=3`，403/429 视为限流不重试并进入冷却（按响应头 `x-ratelimit-reset`，缺省 10 分钟，仅拦截版本列表等 API 请求，不拦下载），5xx/超时/网络异常退避重试；设置变化后必须调用 `AppServices.RebuildHttp()`（新实例冷却清零）。

## 7. UI、主题与本地化约定

- 主窗口自绘标题栏（`WindowStyle=None` + `WindowChrome`，标题栏高 48，侧栏宽 340），其余控件在 `MainWindow.xaml.cs` 里动态构造。新增界面元素请沿用现有 helper（`Lbl`/`LblColor`/`LinkButton`/`Card`/`Banner`/`AddInfoRow`）与样式名（`CardStyle`、`WarningBoxStyle`、`InfoBoxStyle`、`ErrorBoxStyle`、`PrimaryButton`、`GhostButton`、`SubtleButton`、`LinkButton`、`IconButton`）。
- 颜色只能通过 `Theme*` 资源（`DynamicResource` / `SetResourceReference` / `Theme.Brush(key)`），不要硬编码颜色。`Themes/Theme.cs` 的 `Keys` 与 `Light/Dark/Classic/Midnight` 四个数组**顺序一一对应且长度一致**，加色值要五处同步。Mica 仅 Win11 build 22621+ 且 `classic`/`midnight` 不启用。
- 图标用 `UiAttach` 的 Geometry（`ui:UiAttach.Icon` / `UiAttach.SetIcon`），不要引入图片资源或图标字体。
- 本地化：
  - XAML 用 `{Binding [key]}`（数据源 `Loc.Instance`，索引器实时查 `App.Services.I18n.T`）；代码用 `I18n.T(key, args)`；语言切换时 `Loc.Instance.RefreshAll()` + `RenderAll()`，设置对话框用 `Relocalize()`。
  - **`zh-CN.json` 与 `en-US.json` 的 key 必须完全一致、值非空、占位符 `{0}` 数量一致**（`TestI18n` 会校验）；同时会扫描源码中形如 `"error.*" / "result.*" / "restore.*" / "reason.*" / "component.*"` 的字符串字面量、`T("...")` 调用和 XAML `{Binding [...]}`，缺失 key 会导致测试失败。
  - 新增错误文案：在 `ErrorKeys.For` 加映射（或直接作为 `ErrorKey`），并把 key 加入两份 JSON。异常中的技术细节通过 `Detail` 字段拼在本地化文案后面，不要把英文异常原文直接作为唯一提示。
- 新增语言（现有流程）：
  1. 复制 `i18n/en-US.json` 为新 culture 文件并翻译全部值（key 集合一致）；
  2. `MFG-AutoUpgrade.csproj` 加 `<EmbeddedResource Include="i18n\<culture>.json" LogicalName="MFG.AutoUpgrade.i18n.<culture>.json" />`；
  3. `App.xaml.cs` 的 `BuiltInCultures` 加入该 culture；
  4. `Core/I18n.cs` 的 `Detect` 按需映射系统语言；
  5. `Views/SettingsDialog.cs` 语言下拉加 `AddComboItem(..., "<culture>", "language.<culture>")`，两份 JSON 补 `language.<culture>` 文案；
  6. 触发 Actions 验证。

## 8. 测试

- 入口 `tests/MFG-AutoUpgrade.Tests/Program.cs`，16 个用例：
  `Settings`、`State`、`RedOtterValidation`、`Library`、`GameResolution`、`NamingAndAssets`、`TargetInspection`、`ZipSafety`、`GitHubClient`（含 `MockHandler` 模拟 HTTP）、`InstallerRedOtter`、`OptionalConflictsKept`、`InstallerGame`、`RestoreUnknown`、`ProcessDetector`、`IniReferences`、`I18n`。
- 测试内自带 `Sandbox`（临时目录 + `AppPaths` + `StateStore`）与 `FakeAssets`（构造 zip/PE 资产并用 `MockHandler` 提供下载），所有测试不访问网络、不改真实游戏目录。新增 Core 行为时照这两个 helper 的方式补用例。
- 修改以下内容时**必须**同步改测试：组件资产选择/命名正则、目标解析与 `amd-presr-install.txt` 解析、安装冲突与还原动作、官方/配套二进制识别、zip 安全限制、i18n 规则。

## 9. 常见维护任务

| 任务 | 要改的地方 |
| --- | --- |
| 上游 release 命名/资产名变化 | `Core/Components.cs` 的 `SelectAsset` / `ComponentNaming`；保留"首个非 rollback zip"回退与 `IsSafeFileName` 校验；同步 `TargetInspector` 的目录元数据映射和测试 |
| 新增 / 调整组件 | `ComponentKeys`、`ComponentCatalog`、`Installer`（Plan*/Extract*）、`TargetInspector`、`RestoreService`、`MainWindow` 的固定控件与 `BuildInstallCard`/`BuildStatusCard`、两份 i18n、测试 |
| 改界面 | `Views/MainWindow.xaml(.cs)`、`Views/Dialogs.cs`、`Themes/Controls.xaml`、`Themes/Theme.cs`；注意 WPF 绑定默认双向的历史坑（见 git log：`sidebar Run binding OneWay`），文本绑定显式 `Mode=OneWay` |
| 改设置或状态字段 | `SettingsStore`（`Normalize*`/Load/Save 同步）、`StateStore`（Load/Save 同步，保持 schema 兼容：缺失字段取默认、未知字段忽略）、`AppServices`、`SettingsDialog` |
| 改翻译 | 只动 `i18n/*.json`，两份同步 |
| 升级版本号发版 | 修改根目录 `VERSION`（纯 `x.y.z`，无 BOM）并提交，然后触发 `release`，无需手填版本号；`csproj` 的 `Version`/`AssemblyVersion`/`FileVersion` 从 `VERSION` 读取，`app.manifest` 的 `assemblyIdentity version` 由 `StampAppManifest` target 在编译前写入 `obj\app.stamped.manifest` |

## 10. 已知坑与细则

- **XeFG 资产**：`-rollback` 资产必须跳过；`dlssg-to-xefg-aco-unified-x64.zip` 是旧版命名，文件夹名固定并映射为 tag `v4-preview`。
- **dlssg-to-xefg zip 结构**：可能带 `custom/dlssg-to-xefg/` 外层前缀，也可能直接是 `dlssg/` 或扁平文件；`ExtractFakeMichau` 已处理三种情况，提取后必须存在 `dlssg\dlssg_to_xefg_intel_is_better.dll`。
- **XeFG zip 结构**：包内条目统一放到 `dlssg\` 下，provider DLL 落到 `dlssg\dlssg_to_xefg_intel_is_better.dll`。
- **`SHA256SUMS.txt`**：位于 RedOtter 目录，每行 `<64位hash> *OptiScaler.dll`；解析结果按文件 mtime 缓存于静态字典。游戏目标需要传入 `redOtterDir` 才能用该清单识别官方本体。
- **路径安全**：`proxy=` 只取 `Path.GetFileName`；`pluginDir=` 必须 `IsUnderDirectory(gameRoot, ...)`；删除目录用 `FileSystemUtil.DeleteDirectory`（不跟进 reparse point）；枚举 custom 目录时跳过 reparse point。
- **游戏运行检测只针对 `game` 目标**，不对 RedOtter 目录做进程检查。
- **`IsMfgAsiFileName`** 仅认 `MFGUnlocker*` 前缀的 `.asi`，其他 `.asi`（如 `XeFGUnlock.asi`、`CameraFilters.asi`）一律不碰。
- **可选的旧版 MFG/手动 provider**：`PlanMfg` 中 `MFGUnlocker*.asi` 若非 `MFGUnlocker-<tag>.asi` 形式一律按 `old-asi-manual`（可选、默认保留）。
- **配置对象是静态的**：`App.Services` 供 `Loc` 与全局逻辑使用；不要在其他类里另建一套 `AppServices`。
- **错误链路**：底层抛异常 → `ErrorKeys.For(ex)` 得到 i18n key → 界面用 `T(key)` 显示，`Detail` 附技术细节。
- **data 目录识别官方快照**：RedOtter 目标的 official 判定除了 state 记录，还认 `data\official\redotter\<sha>\OptiScaler.dll` 文件是否存在。
- **`release/` 与 `log/`** 是本地构建/调试产物（未跟踪），不要打包或提交；真正发布走 `release.yml`。
- 历史修复可参考 `git log`（关键词：startup crash、invisible textbox、offical binary detection、optional conflicts、library binding OneWay）。

## 11. 提交前自检

- [ ] 只改了与任务相关的文件，没有顺手重构或改业务逻辑。
- [ ] 新代码是 C# 7.3 语法，`Core/` 下没有引用 WPF / `System.Windows`。
- [ ] 新增或修改的文案在 `zh-CN.json` 与 `en-US.json` 两份都有，占位符数量一致。
- [ ] 涉及 4.2–4.5 行为的改动有对应测试更新。
- [ ] 没有未经用户明确同意改动 `OptiScaler.ini` 相关的读写边界（当前已同意的只有覆盖安装弹窗开关发起的旧插件名称引用更新）。
- [ ] 没有提交 `release/`、`log/`、`data/`、`.workbuddy/`，没有擅自 push / 打 tag / 改版本号。
- [ ] 回复中说明"本机未编译，需手动触发 GitHub Actions（`build` 或 `release`）验证"。

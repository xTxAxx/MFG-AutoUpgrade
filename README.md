# MFG AutoUpgrade

为 RedOtter 和 RedOtter 安装的游戏安装 / 更新 MFG 相关组件的小工具（C# .NET Framework 4.8 + WPF，单文件 exe，无第三方运行时依赖）。

- 组件：MFG Unlocker、dlssg-to-xefg（FakeMichau）、XeFG Native ACO（Overclockers），以及可选的配套 OptiScaler（`dashdogy/OptiScaler` 的 `mfgunlocker-v*` 构建）。
- 只读识别 RedOtter 游戏库（默认 `%LOCALAPPDATA%\OptScalerNR\Launcher\library.json`）与 `amd-presr-install.txt`；不读取、不修改 `OptiScaler.ini`。
- 一键还原 RedOtter 官方原版 OptiScaler 并移除 MFG 文件；替换配套 OptiScaler 前自动备份官方原版。
- 中英双语，5 种主题，直连 / 跟随系统 / 手动代理。

详细需求与边界见 `MFG-AutoUpgrade-plan.md`。

## 编译与测试

本机不编译。所有构建与测试只在 GitHub Actions 中手动触发：

1. 把仓库推送到 GitHub。
2. 打开 Actions → `build` 工作流 → "Run workflow"。
3. `test` job 运行 `tests\MFG-AutoUpgrade.Tests`（沙盒集成测试 + i18n 检查）。
4. `build` job 上传 artifact `MFG-AutoUpgrade`，其中只有单个 `MFG-AutoUpgrade.exe`。

## 数据目录

默认 `<exe 所在目录>\data\`（设置、状态、官方快照、Release 缓存、下载缓存、日志）。如果 exe 所在目录不可写，会回退到 `%LOCALAPPDATA%\MFG-AutoUpgrade\data\`。

## 新增语言

1. 在 `src\MFG-AutoUpgrade\i18n\` 下复制 `en-US.json` 为新文件，例如 `ja-JP.json`，翻译所有 key 的值（key 集合必须一致）。
2. 在 `src\MFG-AutoUpgrade\MFG-AutoUpgrade.csproj` 中添加对应的 `EmbeddedResource`（`LogicalName="MFG.AutoUpgrade.i18n.ja-JP.json"`）。
3. 在 `src\MFG-AutoUpgrade\App.xaml.cs` 的 `BuiltInCultures` 数组中加入 `"ja-JP"`，并在 `Core\I18n.cs` 的 `Detect` 方法里按需要把对应系统语言映射到它。
4. 在 `Views\SettingsDialog.cs` 的语言下拉中增加一项（`language.ja-JP` 文案）。
5. 重新手动触发 GitHub Actions 编译。

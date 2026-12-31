# MFG AutoUpgrade

MFG AutoUpgrade 是一个 Windows 小型工具，为通过 RedOtter 以 OptiScaler 模式安装过的游戏提供多帧生成（MFG）插件的安装与更新。

![MFG AutoUpgrade 主界面](docs/screenshot.png)

本项目的界面和部分底层实现直接沿用、参考了 [RedOtter](https://github.com/TheAutomatic/dlss-5-amd-project)（作者 [TheAutomatic](https://github.com/TheAutomatic)）：

- **界面**：配色与主题体系（`Themes/Theme.cs` 源自 RedOtter 的 `LauncherTheme.cs`）、控件样式（`Themes/Controls.xaml` 源自 `DialogTheme.xaml`）、无边框窗口外观与“左侧栏 + 右侧详情区”的整体布局（`Views/MainWindow.xaml` 沿用了 RedOtter 的窗口设置与结构），以及侧栏游戏行的封面缩略图、状态圆点和“全部 / 已安装 / 未安装 / 按来源”分类筛选用法。
- **代码**：`Views/LocalArtwork.cs` 移植自 RedOtter 的 `LocalArtwork.cs`（后台加载本地封面图、调用 Windows Shell 从游戏 exe 提取图标）；游戏库读取按 RedOtter 写入的 `library.json` 格式实现。
- **除此之外**，插件的下载、安装、更新、还原、状态判断和冲突处理等业务逻辑为本项目自行实现。

RedOtter 是一个非常出色的开源项目。特别感谢它的作者 TheAutomatic 和贡献者：正是因为有了 RedOtter，管理 OptiScaler 和这些多帧生成插件才变得这么省事；也感谢他们以非商业许可开放成果，让本项目得以在其基础上修改和延续（详见 [NOTICE.md](NOTICE.md)）。用过 RedOtter 的话，本软件的界面基本不需要重新适应。

## 使用教程

1. 先在 RedOtter 中对该游戏使用 OptiScaler 模式完成安装。
2. 打开本软件（从 [Releases](https://github.com/xTxAxx/MFG-AutoUpgrade/releases) 下载解压后运行 `MFG-AutoUpgrade.exe`）。软件理论上会自动识别游戏库与已安装的游戏，在左侧列表点击你要安装插件的游戏。
3. 勾选要安装的插件（可同时勾选多个，也能在下拉框中切换版本），点击"安装所选"即可。安装区域右上角也有"一键升级"按钮，可将全部组件切换到最新版本并开始安装。

## 相关项目

- [RedOtter](https://github.com/TheAutomatic/dlss-5-amd-project)：安装并管理游戏 OptiScaler 的工具，本软件只操作它安装的游戏和目录。
- [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker)：MFG 帧生成插件（`.asi` 形式）。
- [dlssg-to-xefg](https://github.com/FakeMichau/dlssg-to-xefg)：多帧生成插件（provider 形式）。
- [XeFG Native ACO](https://github.com/Overclockers/XeFG-Native-ACO)：多帧生成插件（provider 形式）。
- [MFGUnlocker 1.8+ 配套 OptiScaler](https://github.com/dashdogy/OptiScaler)：`dashdogy/OptiScaler` 中 `mfgunlocker-v*` 构建的 OptiScaler，与 MFG Unlocker 1.8+ 配套使用（可选）。

本软件只负责下载、安装、更新和还原，真正实现功能的都是上面这些项目，感谢它们的作者与贡献者。

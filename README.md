# MFG AutoUpgrade

MFG AutoUpgrade 是一个 Windows 小型工具，为通过 RedOtter 以 OptiScaler 模式安装过的游戏提供多帧生成（MFG）插件的安装与更新。

![MFG AutoUpgrade 主界面](docs/screenshot.png)

本项目的界面几乎完全模仿 RedOtter：配色、控件样式和整体布局都沿用了 RedOtter 的设计，用过 RedOtter 的话基本不需要重新适应。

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

# MFG AutoUpgrade

> **声明：本项目是完全的 vibe coding 产物。** 全部代码、界面与文档均由 AI 生成，作者只负责提出需求、体验效果和决定取舍。请据此评估是否使用。

## 本项目用到的其他项目

MFG AutoUpgrade 只是一个负责"下载、安装、更新、还原"的辅助工具，真正干活的组件都来自下面这些项目：

| 项目 | 作者 | 说明 | 链接 |
| --- | --- | --- | --- |
| RedOtter | TheAutomatic | 安装并管理游戏 OptiScaler 的工具；本工具操作的就是 RedOtter 目录和它安装的游戏 | https://github.com/TheAutomatic/dlss-5-amd-project |
| MFG Unlocker | dashdogy | 帧生成插件（`.asi` 形式） | https://github.com/dashdogy/MFG-Unlocker |
| dlssg-to-xefg | FakeMichau | 帧生成插件（provider 形式） | https://github.com/FakeMichau/dlssg-to-xefg |
| XeFG Native ACO | Overclockers | 帧生成插件（provider 形式） | https://github.com/Overclockers/XeFG-Native-ACO |
| MFGUnlocker 1.8+ 配套 OptiScaler | dashdogy | `dashdogy/OptiScaler` 仓库中的 `mfgunlocker-v*` 构建，与 MFG Unlocker 1.8+ 配套使用（可选） | https://github.com/dashdogy/OptiScaler |

本工具的界面主题与控件样式改写自 RedOtter 的启动器代码，具体来源与协议义务见 [NOTICE.md](NOTICE.md)。

**衷心感谢 RedOtter、MFG Unlocker、dlssg-to-xefg、XeFG Native ACO 和配套 OptiScaler 的所有作者与贡献者。** 这些项目的成果和版权都属于各自的作者；本工具只是把下载、替换、还原这些重复步骤自动化，没有他们的付出就没有这个工具。

## 本项目是干什么的

MFG AutoUpgrade 是一个 Windows 小工具，用来给 **RedOtter 目录本身** 以及 **通过 RedOtter 安装的游戏** 一键安装、更新和还原 MFG 相关组件：

- 三个帧生成插件：MFG Unlocker、dlssg-to-xefg、XeFG Native ACO，会自动从 GitHub 获取最新版本列表并下载；
- 可选的 MFGUnlocker 1.8+ 配套 OptiScaler，版本号与 MFG Unlocker 对应；
- 替换前自动备份官方原版 OptiScaler，之后可以一键还原为官方原版并移除 MFG 文件。

![MFG AutoUpgrade 主界面](docs/screenshot.png)

## 使用前提

**必须先使用 RedOtter 安装官方 OptiScaler 之后，本工具才能使用。**

本工具不包含 RedOtter、OptiScaler 和任何一个插件，也不会替你安装它们：

- 先在 RedOtter 中装好官方 OptiScaler（RedOtter 目录本身，或者以 optiscaler 方式安装的游戏）；
- 如果游戏在列表里显示"RedOtter 未安装"或"不适用"，说明它还没有通过 RedOtter 装好官方 OptiScaler，请先在 RedOtter 里处理，再回来刷新。

## 使用教程

1. **下载运行**：从 Releases 页面下载 `MFG-AutoUpgrade-v<版本号>.zip`，解压出 `MFG-AutoUpgrade` 文件夹（里面是 `MFG-AutoUpgrade.exe`），放到任意位置，双击即可运行，无需安装。升级时直接解压覆盖旧文件夹即可，数据目录（`data`）会保留。
2. **选择 RedOtter**：第一次打开时点击"选择 RedOtter.exe"，选中 RedOtter 解压包根目录里的 `RedOtter.exe`。左侧卡片显示"目录有效"后即可进入下一步。
3. **选择要操作的对象**：
   - 点击左侧的 **RedOtter 卡片**：操作 RedOtter 目录本身。装到这里的插件，之后用 RedOtter 安装或更新游戏时会自动带进游戏。
   - 点击左侧 **游戏库里的某个游戏**：只操作这一个游戏，适合游戏更新后单独补装或单独还原。
4. **安装 / 更新**：在"安装 / 更新 MFG 组件"卡片里勾选要装的组件，每个组件在下拉框中选择版本。
   - 三个帧生成插件可以一起安装，进入游戏后在 OptiScaler 菜单里切换要使用的那个。
   - "MFGUnlocker 1.8+ 配套 OptiScaler"是可选项，建议与 MFG Unlocker 版本对应（例如 MFG Unlocker v1.8.2 搭配 mfgunlocker-v1.8.2）。
   - 点"安装所选"。如果弹出覆盖提示，确认即可；如果提示游戏正在运行，先关闭游戏再重试。
5. **移除与还原**：想恢复干净状态时，点安装按钮旁边的"移除与还原"，勾选要删除的项目并确认（把当前游戏或 RedOtter 目录还原为官方原版 OptiScaler，并移除 MFG Unlocker 和 dlssg-to-xefg / XeFG-ACO 插件）。之前安装配套 OptiScaler 时会自动备份官方原版，这里会用备份恢复。

几个小提示：

- 本工具仅适用于 AMD 显卡。
- 用 RedOtter 更新或重装游戏后，配套 OptiScaler 可能被覆盖，回到本工具重新安装一次即可。
- 设置中可以切换界面语言（简体中文 / English）、界面主题、网络代理（版本列表和组件从 GitHub 下载，网络不好时可以改代理），以及手动指定游戏库文件的位置。
- 游戏库列表来自 RedOtter 自己的记录，本工具只读取，不会修改它，也不会改动 `OptiScaler.ini`。

## 许可

本项目以 [PolyForm Noncommercial License 1.0.0](LICENSE) 发布，仅限非商业用途：不得出售，不得收费分发或打包，也不得提供付费下载、付费安装或调试服务。本项目免费提供，如果你付费购买过，请立即申请退款。

部分界面代码来自 RedOtter；来源说明、上游 `Required Notice` 原文行，以及运行时下载的各第三方组件协议见 [NOTICE.md](NOTICE.md)。

---

维护与二次开发说明见 [AGENTS.md](AGENTS.md)。

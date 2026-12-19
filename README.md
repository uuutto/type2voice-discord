# Type2Voice 2.0

在 Windows 上用打字参与 Discord 语音聊天。输入中文后按 **Enter** 发言，按 **Esc** 停止。下一句可以直接打断上一句，也可以排队播放。常用语可以提前合成，收藏的原声可以直接重播。

[下载 Windows x64 版](https://github.com/uuutto/type2voice-discord/releases/latest) · [使用说明](next/STUDIO.md) · [命令行工具](next/README.md)

![Type2Voice 主界面，包含音色选择、快捷发言和最近发言](docs/studio.png)

## 第一次发言

1. 从 Releases 下载带有 `win-x64` 的 ZIP，完整解压到单独的文件夹，双击 `Type2Voice.exe`。也可以运行 `Install.cmd` 安装到个人目录并创建桌面快捷方式。程序自带 .NET 10，界面需要 Microsoft Edge WebView2 Runtime。
2. 在「设置 → 音色与服务」填入豆包或 MiniMax 的 API Key。点主界面的头像选择音色，程序会使用对应的服务。本地四时小路需要单独配置，详见下表。
3. 在「音频与播报」里选好耳机试听设备。输入一段文字，点三角形试听。用于 Discord 时，先安装虚拟声卡，将软件的发送设备设为 **CABLE Input**，将 Discord 的麦克风设为 **CABLE Output**。
4. 按 **Enter** 发送，**Shift + Enter** 换行。快捷键只在应用内生效。默认关闭窗口会收起到托盘，更新程序前请从托盘菜单退出。

## 可用音色和语言

| 服务 | 准备工作 | 使用方式 |
| --- | --- | --- |
| 豆包 | 开通语音合成 2.0 并配置密钥 | 可选刘飞 2.0、爽快思思 2.0、Vivi 等音色，也可按 ID 添加 |
| MiniMax | 配置语音服务密钥 | 流式合成，可调语速、音量，支持自定义音色 ID |
| 本地四时小路 | 在「本地模型」中选择已配置 VoxCPM2 s0160 的可信 voice-studio 目录 | 仅中文，支持语气选择、预加载、空闲卸载与可用时的 CUDA 计算图加速 |

云端可选中文、日文或英文输出。日英翻译优先使用词典和缓存，缺少译文时默认调用 MiniMax，可能产生额外费用。可在设置中限制为仅使用本地译文。云端合成会将要播报的文字发送给对应服务。

## 快捷发言和记录

- 右键编辑快捷发言，拖动排序。「准备缓存」会合成缺少的短语，云端可能计费。固定快捷发言保留原声，无需重新合成。
- 点最近发言旁的星标收藏录音，支持文件夹、搜索、导入和导出。在「界面与外观」可以隐藏快捷发言、语言切换或记录区。
- 默认资料目录为 `%USERPROFILE%\.Type2Voice\Studio`。服务密钥保存在 Windows 凭据管理器。备份可能包含私人文字和音频，请妥善保存。
- 发布包不含 API 密钥、个人资料、录音、缓存、本地模型、Python 环境或虚拟声卡驱动。

## 从源码构建

在 Windows x64 上安装 .NET 10 SDK 和 PowerShell 7，在仓库根目录运行以下命令。

```powershell
.\next\scripts\verify.ps1
.\next\scripts\publish-desktop.ps1
```

成功后双击根目录的 `启动.bat`，或使用 `.artifacts\Type2Voice-2.0-win-x64.zip`。当前桌面应用的入口是 `next/src/Type2Voice.Studio`，旧版 WPF 项目保留供兼容性测试。

默认测试不调用付费服务。要验证本地合成，可将 `TYPE2VOICE_TEST_STUDIO` 设置为工作室的绝对路径后运行验证脚本。验证虚拟声卡前请退出通话，以下命令会实际输出测试音。

```powershell
$env:TYPE2VOICE_TEST_CABLE = 'CABLE Input'
.\next\scripts\verify.ps1 -Hardware
```

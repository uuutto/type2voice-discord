# Type2Voice 命令行工具

本页介绍独立的命令行工具。桌面程序请看 [2.0 使用说明](STUDIO.md)。

支持MiniMax WebSocket 实时 PCM → 前导数字静音处理 → 有界音频缓冲 → 状态独立的重采样 → WASAPI；新句打断与停止；完整音频原子缓存、校验及 LRU 淘汰。缓存最大 200MB，单条最长 2 分钟，键包含文本及合成参数；音频保存在本机，请勿把缓存目录当作公开附件分享。

## 快速运行

运行 `next/scripts/publish.ps1` 后生成的自包含版本位于项目根目录 `.artifacts/core-win-x64/Type2Voice.Cli.exe`，无须 Python 或 .NET SDK。也可用下面的源码命令。默认只选择唯一匹配 `CABLE Input` 的设备，缺失或匹配多个时会报错；可以用端点 ID 明确选择，绝不自动改到扬声器。

当前工作目录内可双击 `next/启动核心.bat`：启动新的交互核心，并显式读取原配置凭据；不会启动旧程序。可分发运行包为 `.artifacts/Type2Voice-Core-win-x64.zip`，不包含原配置、密钥或用户缓存。重建运行包使用 `next/scripts/publish.ps1`。

在项目根目录 PowerShell 执行：

```powershell
# 源码构建需要 .NET 10 SDK；如存在 .tools/sdk，包装脚本会优先使用。
.\next\scripts\dotnet.ps1 build .\next\Type2Voice.slnx -c Release
.\next\scripts\dotnet.ps1 run --project .\next\src\Type2Voice.Cli -c Release --no-build -- devices

$env:MINIMAX_API_KEY = '你的 API Key'
.\next\scripts\dotnet.ps1 run --project .\next\src\Type2Voice.Cli -c Release --no-build -- interactive --device 'CABLE Input'
```

输入句子后 Enter 播报；新句打断旧句。`/stop` 停止，`/prepare 撤退` 生成短语缓存，`/quit` 退出。准备缓存与未命中的普通文本都会调用付费 API。已缓存的相同文本和参数可断网播放，无须 API Key。

独立命令：

```powershell
.artifacts\core-win-x64\Type2Voice.Cli.exe prepare --text '撤退'
.artifacts\core-win-x64\Type2Voice.Cli.exe speak --text '撤退' --device 'CABLE Input'
```

支持 `--voice`（真实 voice_id）、`--model`、`--speed`、`--pitch`、`--language`、`--cache` 和官方 `--endpoint`。默认模型 `speech-2.8-turbo`，音色 `Chinese (Mandarin)_Crisp_Girl`，24kHz 单声道 PCM。端点输出格式自动转换到实际设备混音格式。

已有项目配置可通过显式参数 `--legacy-key-file config.yaml` 仅在内存读取其凭据，环境变量优先；不会迁移旧业务代码、复制密钥或修改配置。桌面版另有凭据管理和设置界面。

## 验证

```powershell
# 自动测试，无云端调用、无音频输出。
.\next\scripts\verify.ps1

# 合成测试音，真实设备长缓存播放 + 500 次打断，无云端调用。
.\next\scripts\verify.ps1 -Hardware

# 一次短句云合成（缓存未命中时计费），随后五次本地重播，并测试停止。
.artifacts\core-win-x64\Type2Voice.Cli.exe probe --device 'CABLE Input' --cache '.artifacts/probe-new' --legacy-key-file config.yaml
```

`probe` 对选定输出端点做 WASAPI loopback 回采，报告首段 PCM、首个可闻电平、缓存重播及停止残留。请使用没有其他程序发声的虚拟端点；回采捕获端点混音，不是独立源识别。`FirstRenderCallbackMs` 只是提交渲染回调的时间，不等于实际出声。5 次缓存样本不足以说明长期 p95。

## 项目结构

- `src/Type2Voice.Core`：请求、协议、解码、取消调度、缓存、有界缓冲。
- `src/Type2Voice.Windows`：端点选择、WASAPI 播放、回采测量。
- `src/Type2Voice.Cli`：可运行的核心验证入口。
- `tests/Type2Voice.Tests`：离线行为回归测试。
- `scripts`：本地 SDK 包装与构建验证。

依赖版本固定于项目文件。构建只从 NuGet 获取包；CLI 合成使用选定的 MiniMax 官方端点。取消时主动关闭旧连接，不关闭证书校验，不输出鉴权头或完整云端响应。

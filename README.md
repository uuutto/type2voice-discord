<h1 align="center">Type2Voice</h1>

<p align="center"><strong>用文字加入 Discord 语音聊天</strong><br>
在 Windows 上输入中文，用豆包、MiniMax 或本地音色说出来。</p>

<p align="center">
  <a href="https://github.com/uuutto/type2voice-discord/releases/download/v2.1.0/Type2Voice-2.1.0-win-x64.zip"><strong>下载 Windows 版 v2.1.0</strong></a>
  · <a href="https://github.com/uuutto/type2voice-discord/releases/latest">最新版本与校验文件</a>
  · <a href="next/STUDIO.md">完整使用手册</a>
</p>

<p align="center">
  <a href="#安装与启动">安装</a> · <a href="#配置豆包语音">豆包</a> · <a href="#配置-minimax">MiniMax</a> · <a href="#接入-discord">Discord</a> · <a href="#音色与语言">音色与语言</a> · <a href="#gpt-sovits-v5">GPT-SoVITS V5</a> · <a href="#本地四时小路">四时小路</a> · <a href="#常见问题">常见问题</a>
</p>

<p align="center">
  <img src="docs/studio.png" width="740" alt="主窗口里选中豆包刘飞，输入一句中文，下方可以一键发言、重播历史语音或收藏原声">
  <br><sub>Type2Voice 2.0 主窗口 · 截图中的发言记录和设备名称为演示数据</sub>
</p>

## 能做什么

- **边合成边播放**　云端语音支持流式播放。新消息默认打断上一句，也能切到「连续播报」提前合成下一句，或用「顺序播放」逐句读完。
- **点头像换声音**　豆包、MiniMax 和本地音色在同一个音色库里。按来源筛选，点星标加入常用，每个音色可以设置不同的语速和音量。
- **中文输入，三语输出**　用云端或 GPT-SoVITS V5 音色说中文、日文或英文。常用游戏术语可以自己写译文，避免每次重新翻译。
- **常用语一键发出**　把「收到」「不赖」「不行」「我靠」换成自己的口头禅。提前合成后，带绿点的短语可以直接播放。
- **保留喜欢的那一遍**　在最近发言中点星标，收藏这次合成的原声。支持分文件夹整理、裁剪副本、导入 WAV / MP3 和导出 WAV。
- **只留需要的控件**　可隐藏语言、快捷发言和记录区。游戏时切到迷你模式并置顶，默认关闭窗口后常驻托盘。

<p align="center"><img src="docs/mini.png" width="540" alt="置顶用的迷你窗口，保留音色、语言、输入框和快捷发言"></p>

## 第一次用怎么选

| 想做的事 | 需要准备什么 |
| --- | --- |
| 用刘飞、爽快思思或 Vivi 说中文 | 只配 [豆包语音](#配置豆包语音) |
| 用清脆女声、温暖闺蜜等音色说话 | 只配 [MiniMax](#配置-minimax) |
| 输入任意中文，自动翻译成日文或英文再播报 | MiniMax 文本服务权限。使用豆包音色时还要配置豆包语音 |
| 只想播放已有音频 | 在「收藏夹 → 导入音频」选择 WAV / MP3，无需 API Key |
| 已有 GPT-SoVITS V5 的 `.ckpt` 和 `.pth` | 准备 V5 引擎和 3–10 秒参考录音，[导入 Dev / Turbo 音色](#gpt-sovits-v5) |
| 已有四时小路专用工作室 | 直接配置 [本地模型](#本地四时小路)，只支持中文 |

**建议先用耳机试听，再接入 Discord。** 这样能把语音服务和虚拟声卡分开测试。只在本机播放可以跳过虚拟声卡安装。

## 安装与启动

适用于 **Windows x64**。发布包自带 .NET 10，云端合成无需安装 Python。使用云端服务需要自备 API Key。

1. 打开 [Releases](https://github.com/uuutto/type2voice-discord/releases/latest)，在 **Assets** 中下载文件名以 `win-x64.zip` 结尾的程序包。`Source code` 用于自行编译，`.sha256` 用于校验下载。
2. 右键 ZIP，选择「全部解压」，解压到一个单独的文件夹。保留其中的 `ui`、`local` 和 DLL 等文件。
3. 想直接使用，双击 `Type2Voice.exe`。想创建桌面快捷方式，双击 `Install.cmd`，程序会安装到 `%LOCALAPPDATA%\Programs\Type2Voice\Studio`。
4. 点击右上角齿轮，进入「音频与播报」。把「耳机试听设备」设为实际使用的耳机。若只有一副耳机且它已被选作「发送设备」，先把「发送设备」改回「选择设备」，再选耳机试听。
5. 按下方教程配置一家语音服务或导入本地音色，点主窗口头像，选中该服务的音色。点**头像旁的三角形**试听，声音只会送往耳机。

若窗口无法显示或提示缺少 WebView2，请安装微软的 [WebView2 常青运行时](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/)，再重新启动。

<details>
<summary>校验下载、更新与备份</summary>

- 在下载目录打开 PowerShell，运行 `Get-FileHash .\Type2Voice-2.1.0-win-x64.zip -Algorithm SHA256`，将结果与同一版本的 `.sha256` 文件对照。
- 更新前可在「设置 → 记录与存储 → 备份资料库」保存一份备份。右键系统托盘图标选「退出」，再完整解压新版本。安装版重新运行 `Install.cmd`，直接运行版打开新文件夹里的程序。
- 两种启动方式默认共用 `%USERPROFILE%\.Type2Voice\Studio`。备份可能包含私人文字和录音，请勿公开上传。

</details>

## 配置语音服务

打开 **设置 → 音色与服务**。找到要用的服务，点「配置密钥」，粘贴完整的 API Key 并点「保存」。只填密钥本身，无需添加引号、`Bearer` 或接口地址。

<p align="center"><img src="docs/api.png" width="660" alt="音色与服务页面，可分别配置豆包和 MiniMax 密钥，下方可选 MiniMax 服务区域和合成模型"></p>

> [!IMPORTANT]
> 「已有密钥」表示程序找到了凭据。试听可能复用旧录音。要验证新密钥，请把发送设备选为本机扬声器或耳机，用对应音色发送一句没合成过的话。首次试听、云端合成、准备缓存和在线翻译都可能使用额度。

### 配置豆包语音

1. 登录火山引擎，打开 [豆包语音 · 开通管理](https://console.volcengine.com/speech/new/setting/activate?ResourceID=volc.seedicl.default&projectName=default)。先看左上角的项目名称，初次使用可选默认项目。
2. 找到 **豆包语音合成模型 2.0**，按页面提示确认计费方式和协议，完成开通。Type2Voice 使用的资源 ID 是 `seed-tts-2.0`。
3. 在**同一个项目**里打开 [API 管理](https://console.volcengine.com/speech/new/setting/apikeys?ResourceID=volc.seedicl.default&projectName=default)，创建并复制 API Key。链接会打开默认项目，使用其他项目时请重新确认。若只看到 App ID、Access Token、Secret Key，请参考 [新版控制台指引](https://docs.volcengine.com/docs/doubao-voice/console-guidance?lang=zh) 切换入口。
4. 回到 Type2Voice，在「豆包」这一行点「配置密钥」，粘贴并保存。回到主窗口，点头像 →「豆包」→「刘飞 2.0」或「爽快思思 2.0」，切到中文，点三角形试听。

<p align="center"><img src="docs/key.png" width="390" alt="豆包密钥弹窗中只需填写 API Key，点右下角保存"></p>

### 配置 MiniMax

1. 在下表选择自己的账号所在区域，登录对应的开放平台。以下以按量付费的 API Key 为例。
2. 在密钥页创建一把新密钥并复制。确认账号有可用余额或额度。若要自动翻译，还需有文本模型的调用权限。
3. 在 Type2Voice 的「音色与服务」中先选对 **MiniMax 服务区域**，再点 MiniMax 右侧的「配置密钥」并保存。语音和翻译共用此区域及密钥。
4. 初次使用保留合成模型 `speech-2.8-turbo`。回到主窗口，点头像 →「MiniMax」→「清脆女声」，点三角形试听。

| 软件中的服务区域 | 创建密钥的入口 | 官方说明 |
| --- | --- | --- |
| 中国区 | [接口密钥](https://platform.minimax.cn/console/keys) → 创建新的 API Key | [账号与付费准备](https://platform.minimax.cn/docs/guides/quickstart-preparation) |
| 国际区 | [API Keys](https://platform.minimax.io/console/keys) → Create new secret key | [API Overview](https://platform.minimax.io/docs/api-reference/api-overview) |

<details>
<summary>密钥存在哪里，怎样更换或移除？</summary>

软件将密钥保存到 Windows 凭据管理器。回到「音色与服务 → 更新密钥」，可以粘贴新密钥，或点「移除已保存密钥」。

已设置的环境变量 `DOUBAO_API_KEY` 和 `MINIMAX_API_KEY` 优先于界面中保存的值。更改环境变量后请从托盘退出并重新打开软件。不要把密钥贴到 GitHub Issue、截图或公开配置里。

</details>

## 接入 Discord

Type2Voice 将语音送进虚拟声卡的一端，Discord 从另一端收音。**在 Type2Voice 里选 Input，在 Discord 里选 Output。**

1. 从 [VB-Audio 官网](https://vb-audio.com/Cable/) 下载 Windows 版 VB-CABLE 驱动。完整解压，以管理员身份运行对应的安装程序，完成后重启电脑。已经装好的可以跳过。
2. 打开 Type2Voice 的「设置 → 音频与播报」，按下表选择设备。如列表中没有新设备，点「刷新并重连」。
3. 打开 Discord 的「用户设置 → 语音和视频」，配置输入和输出。无需修改 Windows 默认播放设备。

| 应用 | 选项 | 选择 |
| --- | --- | --- |
| Type2Voice | 发送设备 | **CABLE Input** |
| Type2Voice | 耳机试听设备 | 实际使用的耳机 |
| Discord | 输入设备（麦克风） | **CABLE Output** |
| Discord | 输出设备 | 实际使用的耳机 |

<p align="center"><img src="docs/audio.png" width="660" alt="音频与播报设置，发送设备为 CABLE Input，耳机试听设备为 USB 耳机"></p>

**验证队友能否听到**　在加入语音频道前打开 Discord 的[麦克风测试](https://support.discord.com/hc/en-us/articles/360020641332-Mic-Testing)。保持「发送时同时监听」关闭，选一个已配置的云端音色，输入一句新话，例如「小队集合，今天走右边」，按 <kbd>Enter</kbd>。在 Discord 测试中听到回放，就可以结束测试并加入频道。

- 点头像旁的三角形只试听音色。点纸飞机或按 <kbd>Enter</kbd> 才会把输入的文字送到发送设备。
- 想在通话时也听见自己发送的语音，可打开「发送时同时监听」，单独调节「耳机音量」。
- Discord 选择 CABLE Output 后，队友会听到送进这条虚拟声卡的声音。软件不会自动混入实体麦克风。要恢复真人说话，请将 Discord 输入设备切回麦克风。

## 音色与语言

### 找到和添加音色

点主窗口头像打开音色库。选择音色时会自动切换服务商，点星标后可在「常用」里快速找到它。

<p align="center"><img src="docs/voices.png" width="400" alt="音色库可按常用、豆包、MiniMax 和本地筛选，左下角有添加音色入口"></p>

1. 在 [豆包音色库](https://console.volcengine.com/speech/new/voices?ResourceID=volc.seedtts.default&projectName=default) 复制兼容 2.0 的 Speaker ID，也可以查 [豆包官方音色表](https://docs.volcengine.com/docs/doubao-voice/tone-list-3?lang=zh)。MiniMax 用户复制 [系统音色列表](https://platform.minimax.cn/docs/guides/speech-voice-management) 中的 Voice ID。
2. 点音色库左下角「添加音色」，选择服务商，填写喜欢的显示名称，再粘贴「音色 ID」。保留 ID 的大小写、下划线和内部空格。
3. 点「保存」，新音色会自动选中。以下音色已内置，可用于核对 ID，无需重复添加。

| 服务 | 软件中的名称 | 音色 ID |
| --- | --- | --- |
| 豆包 | 刘飞 2.0 | `zh_male_liufei_uranus_bigtts` |
| 豆包 | 爽快思思 2.0 | `zh_female_shuangkuaisisi_uranus_bigtts` |
| 豆包 | Vivi | `zh_female_vv_uranus_bigtts` |
| MiniMax | 清脆女声 | `Chinese (Mandarin)_Crisp_Girl` |

### 用中文输入，播报日文或英文

选云端或 GPT-SoVITS V5 音色后，在主窗口切换「中文 / 日文 / 英文」。第一次可以在「设置 → 语言与翻译」用「收到」试听三种语言。

- 「收到」「不赖」「不行」「我靠」已有日英译文。其他句子会优先匹配自定义词典和翻译缓存，缺少译文时云端音色默认调用 MiniMax，V5 音色需单独允许在线翻译。不同音色对外语的支持会有差异。
- 在「编辑词典」中每行填写一组 `中文|日文|英文`，例如 `跟我走|ついてきて。|Follow me.`。输入时要与中文一栏整句匹配，包括标点。
- 打开「仅使用本地译文」可停止在线翻译。没有可用译文时，程序会提示补充词典。使用云端音色合成新语音时，仍会把待播报文字发送给对应服务。

## 让常用发言更快

| 方式 | 适合什么情况 | 怎么设置 |
| --- | --- | --- |
| 动态快捷发言 | 换音色、语速或语言后，希望短语也跟着变 | 点快捷栏的「+」添加，右键编辑，拖动排序。到「设置 → 快捷发言」点「准备缓存」 |
| 固定快捷发言 | 想保留某次发音、停顿和语气 | 在「最近发言」或「收藏夹」中点该条的「…」→「设为固定快捷发言」，保存后直接重播 |
| 即时打断 | 上一句没读完就要报新消息 | 在「设置 → 音频与播报 → 播报模式」选「即时打断」 |
| 连续播报 | 有几句话要按顺序说完 | 选「连续播报」，播放当前句时会准备下一句，最多排队 5 条 |

在应用窗口内，<kbd>Enter</kbd> 提交，<kbd>Shift</kbd> + <kbd>Enter</kbd> 换行，<kbd>Esc</kbd> 关闭当前弹层或停止播报。软件不注册全局快捷键。想看合成速度，可在「界面与外观」打开「显示首段音频延迟」。计时到第一段音频写入播放缓冲区为止，队友听见声音还需要经过声卡、Discord 和网络传输。

## GPT-SoVITS V5

支持 **V5 Dev 和 V5 Turbo**。Type2Voice 直接调用本机引擎，不需要启动 WebUI、设置端口或配置语音 API Key。只加载可信来源的 Python 环境与权重，并确认你有权使用所选声音。发布包不含模型、参考音频或 Python 环境。

1. 从 [GPT-SoVITS 项目](https://github.com/bilibili/GPT-SoVITS) 的 [Windows 整合包列表](https://huggingface.co/lj1995/GPT-SoVITS-windows-package/tree/main) 选择 **V5** 版，完整解压。已有可运行的 V5 环境可直接使用。保留预训练模型目录，其中要有 BERT、HuBERT 和 [V5 声码器及所需底模](https://huggingface.co/lj1995/GPT-SoVITS/tree/main/gsv-v5-pretrained)。
2. 点主窗口头像 → **导入 V5**，或打开「设置 → 本地模型 → GPT-SoVITS V5 → 添加音色」。填写音色名称，选择包含 `GPT_SoVITS` 子目录的整合包根目录。程序自动查找 `runtime\python.exe`，使用自建环境时可手动指定解释器。
3. 分别选择同一套音色的 GPT **`.ckpt`** 和 SoVITS **`.pth`**。程序加载时会识别 Dev 或 Turbo。权重可保留在原位置，无需复制到四时小路的工作室。
4. 选择一段 **3–10 秒、清晰、单人说话的 WAV**。填写录音中的实际原文和录音语言。通过「浏览」选择 WAV 时会尝试读取同名 TXT。例如日语录音应填日文原文并选「日文」，中文发言仍在主窗口输入。
5. 点「保存并选用」，回到主窗口点头像旁的三角形试听。确认能发声后，沿用原来的 [Discord 音频设置](#接入-discord)。后续可以在音色库的「本地」分类切换音色，点「… → 配置 V5 权重和参考音频」修改文件。

<p align="center"><img src="docs/sovits.png" width="570" alt="导入 GPT-SoVITS V5 音色，选择引擎、两份权重、参考录音、原文和录音语言"></p>

**想更快开口**　推理设备先选「自动」。CPU 合成可能需要几十秒。可以先到「本地模型」点「预加载」，再到「快捷发言」点「准备缓存」。长文本按句返回，接入 24 kHz 单声道播放链路。一次保留一个 V5 音色，空闲 10 分钟后释放。打断尚未完成的推理会结束工作进程，下次合成新句子需要重新加载。

**语言与隐私**　中文合成在本机完成。日英优先用词典、内置短语或翻译缓存。缺少译文时，只有在该音色勾选允许 MiniMax 在线翻译、关闭「仅使用本地译文」且配置 MiniMax 后，才会在线翻译待发言文字。参考音频、原文和权重不会发送给翻译服务。路径与原文只保存在本机资料目录的 `sovits` 子目录，换电脑恢复资料库后请重新关联文件。备份仍可能含个人发言文字和已保存的合成语音。

## 本地四时小路

这是可选功能，适用于已经有四时小路专用 `voice-studio` 工作室的用户。**仓库和发布包都不提供模型权重、LoRA、参考录音或 Python 环境。** 只用云端语音可跳过本节。

<details>
<summary>查看工作室目录、加载模型和首句预热步骤</summary>

1. 确认原工作室可以运行 VoxCPM2 s0160。根目录中应有 `engine\venv\Scripts\python.exe` 和 `exports\Komichi-VoxCPM2-Share\speak.py`，以及原有的模型和依赖。
2. 打开「设置 → 本地模型 → 选择目录」，选择同时含有 `engine` 与 `exports` 的工作室根目录。程序会执行该目录中的 Python，请只选择可信的工作室。
3. 「推理设备」先选「自动」，点「加载模型」。加载完成后，回到音色库选择「本地 → 四时小路」。
4. 输入不超过 72 个字符的中文，按 <kbd>Enter</kbd> 生成。默认生成后可以先试听，确认后再点「发送」。需要自动发出时可更改「生成后的操作」并设置时限。

<p align="center"><img src="docs/local.png" width="660" alt="本地模型设置中可选择工作室目录、加载模型和调整推理设备"></p>

首次加载会花一些时间。经常使用时可以开启「启动时预加载」并延长空闲卸载时间。游戏需要更多显存时，可按需加载，或把常用句保存为固定快捷发言。

</details>

## 常见问题

| 现象 | 先检查这里 |
| --- | --- |
| 点击安装脚本后无法安装 | 确认已完整解压。在文件夹中双击 `Type2Voice.exe` 也能直接使用 |
| 没装 VB-CABLE，想让电脑直接读出输入的句子 | 将「发送设备」设为耳机或扬声器，再按 <kbd>Enter</kbd>。同一设备不能同时用作独立试听设备 |
| 头像旁的试听有声音，Discord 没声音 | 用「发送」测试。核对 CABLE Input 和 CABLE Output 是否属于同一条线，再检查 Discord 的静音和按键说话设置 |
| 显示已有密钥，旧短语能播，新句子却失败 | 旧短语可能命中缓存。检查所选音色的服务商、余额、豆包项目与 2.0 权限、MiniMax 区域，以及环境变量是否覆盖了新密钥 |
| 「收到」能说日文，自由输入却失败 | 默认短语自带译文。检查 MiniMax 文本服务权限与「仅使用本地译文」开关，或补充整句词典 |
| 关掉窗口后还能看到进程 | 默认会收起到系统托盘。双击图标可恢复窗口，右键选「退出」可彻底关闭 |

<details>
<summary>开发者 · 从源码构建与验证</summary>

在 Windows x64 上安装 .NET 10 SDK 和 PowerShell 7，在仓库根目录运行以下命令。

```powershell
.\next\scripts\verify.ps1
.\next\scripts\publish-desktop.ps1
```

成功后双击根目录的 `启动.bat`，或使用 `.artifacts\Type2Voice-2.1.0-win-x64.zip`。桌面应用入口位于 `next/src/Type2Voice.Studio`，另见 [CLI 说明](next/README.md)。

默认测试不调用付费服务。将 `TYPE2VOICE_TEST_V5` 设为本机可信的 `sovits` 音色 JSON 绝对路径可运行 V5 权重加载和分句合成测试。要验证本地合成，可将 `TYPE2VOICE_TEST_STUDIO` 设置为工作室的绝对路径。验证虚拟声卡前请退出通话，以下命令会实际输出测试音。

```powershell
$env:TYPE2VOICE_TEST_CABLE = 'CABLE Input'
.\next\scripts\verify.ps1 -Hardware
```

</details>

# Chromecast AI Voice IME（Windows 大模型一体化语音输入法）

> 把 **Google Chromecast 语音遥控器（G9N9N）** 变成 Windows 无线 AI 语音输入法 + 全能桌面快捷键遥控器。  
> **免装 `VB-Audio Virtual Cable` 虚拟声卡 · 免装 Python / `.NET SDK` · 支持纯离线大模型识别 · 实时动态语音波形 · 蓝牙连上就能打字。**
>
> 🙏 **开源致谢声明**：本项目基于优秀开源项目 **[zfdang/remote-buddy-windows](https://github.com/zfdang/remote-buddy-windows)**（`GPL-3.0-only`）进行二次开发与功能扩展（新增 BLE 音频内存直通、千问 `Qwen3-ASR-1.7B` / 内置 `Whisper.net` 双离线引擎、实时声音波形悬浮窗、静音/热词幻觉拦截及 4 分项管理界面），特此向原作者的持续维护与辛苦付出致谢！本项目继续严格遵循 `GPL-3.0-only` 开源协议发布。

[![Build Windows x64](https://github.com/lucky889889/chromecast-voice-ime/actions/workflows/build-voice-ime.yml/badge.svg)](https://github.com/lucky889889/chromecast-voice-ime/actions/workflows/build-voice-ime.yml)

---

## 一、核心亮点

- **彻底告别虚拟声卡与软件拼接**：蓝牙低功耗音频（BLE ATVV）解码出的 16 kHz PCM 音频直接走内存喂给语音大模型，识别完成后自动粘贴上屏并无痕恢复原剪贴板——**不需要安装 VB-CABLE，不需要装第三方输入法，不抢桌面麦克风**。
- **双离线大模型引擎任选（断网照样用）**：
  - **⭐ 首推高准确率方案：千问 `Qwen3-ASR-1.7B`**（中文、中英混说、专有名词识别率极高；支持一键无黑框静默托管本机 `start_server.exe`）。
  - **🧠 零门槛极速上手方案：程序内置 `Whisper.net`**（自带 CPU + Vulkan GPU 推理内核，界面内**一键走国内镜像下载 190 MB 模型**，无需安装任何外部服务端，无独显的普通笔记本也能流畅跑）。
- **可选大模型润色（去口水话 / 纠错 / 标点优化）**：内置零延迟本地去语气词正则，并预置 **DeepSeek**、**MiniMax** 与本机/局域网 **Ollama** 润色配置；若断网或超时会自动回退输出识别原文，**绝不丢字**。
- **完整 Chromecast 全按键映射**：支持所有实体键的**单击 / 双击 / 长按**独立动作，以及**按前台应用自动切换按键方案**（例如浏览器、Obsidian、VS Code 各自一套快捷键）；同时兼容 **小米蓝牙语音遥控器 2 Pro（RC003）** 共存。

---

## 二、零基础 5 步开箱使用教程

### 第 1 步：下载 Windows 绿色免安装包（免登录直下）

1. 打开本仓库的 **[Releases 发行版页面](https://github.com/lucky889889/chromecast-voice-ime/releases/latest)**（当前稳定版：**`v1.1.0`**）。
2. 在页面底部 **Assets** 区域，点击下载 **`ChromecastVoiceIME-win-x64-v1.1.0.zip`**（约 115 MB，已自包含完整 `.NET 10` 运行时与推理库，**无需安装 `.NET SDK` 或任何运行环境**）。
3. 将压缩包解压到任意不含特殊字符的目录，例如 `D:\ChromecastVoiceIME\`。

> 备选：如需测试最新开发构建，也可在 [Actions 页面](https://github.com/lucky889889/chromecast-voice-ime/actions/workflows/build-voice-ime.yml) 下载最新绿勾记录底部的 Artifacts。

---

### 第 2 步：把 Chromecast 遥控器连上 Windows 蓝牙

1. 拿起 Chromecast 语音遥控器（G9N9N），**同时长按「返回键 ↩」+「主页键 🏠」约 3–5 秒**，直到底部白色指示灯开始快闪（进入配对模式）。
2. 在 Windows 电脑打开 **设置 → 蓝牙和其他设备 → 添加设备 → 蓝牙**。
3. 在列表中点击 **`Chromecast Remote`** 完成配对并显示「已连接」。

---

### 第 3 步：启动程序

1. 进入刚才解压的目录，找到 **`RemoteBuddy.App.exe`**。
2. **首次使用建议：右键 `RemoteBuddy.App.exe` →「以管理员身份运行」**。
   - *说明*：管理员权限用于启用 Windows `BthPort ETW`，从而完整捕获方向键、OK、返回、主页等所有普通按键；如只需语音打字，普通权限亦可运行。
3. 打开后在左侧点击 **「📱 遥控器连接」**，确认列表已显示并连上 `Chromecast Remote`。

---

### 第 4 步：启用大模型语音输入（2 种纯离线引擎二选一）

点击左侧菜单 **「🎙️ 输入法集成」**，页面最上方即为 **「内置大模型语音输入法」** 配置卡片。按你的电脑情况二选一即可：

#### 方案 A：⭐ 千问 `Qwen3-ASR-1.7B`（首推，中文与中英混说准确率最高）

适合追求极致识别准确率的电脑（支持 NVIDIA/AMD/Intel Vulkan 显卡加速，也兼容纯 CPU）：

1. 准备千问离线服务端：
   - 下载 [CapsWriter-Offline v2.6+](https://github.com/HaujetZhao/CapsWriter-Offline/releases) 与 **`Qwen3-ASR-1.7B`** 模型，放到本程序同级目录并命名为 **`qwen3-asr-server\`**（确保里面有 `start_server.exe` 和 `models\Qwen3-ASR\Qwen3-ASR-1.7B`）；
   - *如果你本机以前已经装过 CapsWriter-Offline*（例如在 `D:\tools\CapsWriter-Offline\start_server.exe`），无需重复拷贝，直接在界面「千问服务端路径」框中填入你的实际路径即可（默认已预填此路径），并**退出旧版 CapsWriter Client 和 SayAll** 以防冲突。
2. 在配置卡片顶部确认已选中 **「⭐ 千问 Qwen3-ASR-1.7B（首推·高准确率纯离线）」** 预设。
3. 点击 **「🚀 静默启动千问服务」**（勾选「自动静默托管启动」后，以后每次开本程序都会无黑框自动拉起服务端，无需再手动启动）。
4. 等待数秒模型加载后点击 **「测试连通性」**，看到 `ASR [✓]` 即可。
5. 点击右上角蓝色按钮 **「一键启用内置语音输入法」**，完成！

#### 方案 B：🧠 程序内置离线 `Whisper`（新手最快 2 分钟上手，无需任何外部服务端）

适合全新 Windows 电脑、没有独立显卡、不想额外下载服务端文件夹的用户：

1. 在配置卡片顶部点击预设按钮 **「🧠 内置轻量 Whisper（零外部文件备用）」**。
2. 「本地离线模型」保持默认的 **`Whisper Small Q5_1（~190 MB · 推荐，无独显流畅）`**（如机器配置较高，也可换选 `Medium` 或 `Large-v3-Turbo`）。
3. 点击右侧 **「⬇ 一键下载模型（国内镜像）」**，等待进度走到 100%（自动走国内 `hf-mirror.com` 高速镜像，模型会保存在本程序同级 `models\` 目录，下载一次后**永久断网离线可用**，整包拷给别的电脑也能直接用）。
4. 点击 **「测试连通性」**，确认提示 `✅ 本地离线语音大模型已就绪`。
5. 点击右上角蓝色按钮 **「一键启用内置语音输入法」**，完成！

---

### 第 5 步（可选）：开启大模型润色（自动去口水话、纠错与排版）

默认已开启**本地零延迟去语气词正则**（自动过滤带停顿的“嗯、呃、额、那个、就是说”等口头禅，0 延迟、不联网）。

如果你想进一步让口述内容自动润色为流畅书面语：
1. 勾选 **「启用大模型（LLM）智能润色纠错」**，或直接点顶部预设按钮：
   - **DeepSeek 润色**：地址 `https://api.deepseek.com/v1/chat/completions`，模型 `deepseek-chat`，填入你的 DeepSeek API Key；
   - **MiniMax 润色**：地址 `https://api.minimaxi.com/v1/chat/completions`，模型 `MiniMax-M3.1-Flash`，填入你的 MiniMax Key；
   - **本地 / 局域网 Ollama（纯离线）**：地址 `http://127.0.0.1:11434/v1/chat/completions`（或局域网 IP），Key 填 `ollama`，模型填如 `qwen3.5:2b` / `qwen2.5:1.5b`。
2. 点击 **「保存配置」** 与 **「测试连通性」**。
3. **断网保护**：即使勾选了云端润色，遇到无网或超时也会自动无缝输出语音识别原文，绝不丢字。

---

## 三、日常使用与 Chromecast 默认键位

1. **语音打字**：把鼠标光标点进微信、浏览器、Word、Obsidian、VS Code 等任意输入框 → **按住遥控器语音键说话，松开即自动识别并粘贴上屏**（屏幕角会显示实时状态：聆听中 → 识别中 → 已上屏；粘贴 250ms 后自动还原你的原剪贴板内容）。
   - *免提说话技巧*：在「遥控器连接」中支持 Chromecast **智能点按切换（Smart Toggle）**，短按一下放手就能免提长说，再按一下结束识别。
2. **默认实体按键速查**（均可在左侧 **「⌨️ 按键映射」** 点遥控器图示自由修改单击/双击/长按，及设置分应用独立映射）：

| Chromecast 按键 | 默认单击动作 | 默认长按动作 |
| :--- | :--- | :--- |
| **语音键（Google 助理）** | 启动 / 结束大模型语音输入 | — |
| **OK（中心圆键）** | `Enter`（确认 / 发送） | `Ctrl + Enter` |
| **返回键** | `Esc`（取消 / 停止） | 删除整行 |
| **电源键** | `Backspace`（退格删字） | — |
| **方向键（上/下/左/右）** | 光标移动 / 翻页 | — |
| **主页键（房子）** | 任务视图 / 切换窗口 | — |
| **音量 + / − / 静音** | 系统音量调节 / 静音 | — |
| **YouTube / Netflix / 输入源** | 上一曲 / 下一曲 / 播放暂停（可自由改成切常用软件或热键） | — |

3. **提升专有名词识别率**：在「常用热词」输入框中用逗号添加你常用的软件名、人名、术语并点击保存即可生效。

---

## 四、硬件与系统配置要求

| 配置项 | 最低配置（无独立显卡 · 纯 CPU） | 标准配置（带独立显卡 · Vulkan 加速，推荐） |
| :--- | :--- | :--- |
| **操作系统** | Windows 10 2004（Build 19041）及以上 / Windows 11（64 位） | Windows 10 / Windows 11（64 位） |
| **蓝牙** | 内置或 USB 蓝牙 4.0+（支持 BLE 低功耗蓝牙） | 内置或 USB 蓝牙 4.0 / 5.0+（BLE） |
| **处理器 (CPU)** | 4 核支持 AVX2（如 Intel 8 代 i3/i5、AMD Ryzen 3000 及以上） | 4 核及以上（如 i5-6500 及以上老 U 配独显即可流畅跑满） |
| **内存 (RAM)** | **8 GB**（跑内置 `Whisper Small Q5_1`）<br>**16 GB**（纯 CPU 跑千问 `Qwen3-ASR-1.7B`） | **16 GB 及以上** |
| **独立显卡 (GPU)** | 无需独立显卡（纯核显 / CPU 推理） | 支持 **Vulkan** 的独显，**4 GB 显存起步，6 GB+ 最佳**<br>（如 GTX 1060 / P106-100 6GB / RTX 3050+ / RX 6600+） |
| **硬盘可用空间** | 1 GB（内置 Whisper Small） / 4 GB（千问 1.7B） | 5 GB+（含千问 1.7B 模型与可选本机 Ollama 润色模型） |
| **推荐模型搭配** | **8 GB 内存**：内置 `Whisper Small Q5_1`（~190 MB）<br>**16 GB 内存**：千问 `Qwen3-ASR-1.7B` 纯 CPU | **千问 `Qwen3-ASR-1.7B`（Vulkan 独显加速）**<br>6 GB 显存实测占用 < 2 GB，识别延迟约 **`0.3s`**；剩余显存还可同时跑本机 1.5B Ollama 润色 |

---

## 五、常见问题排查（FAQ）

<details>
<summary><b>1. 按下语音键没有弹出识别提示，或提示未连接设备？</b></summary>

- 先按一下遥控器方向键唤醒休眠中的遥控器，观察 Windows 蓝牙是否已连接。
- 确认电脑上没有同时运行旧版 `SayAll` 或其他蓝牙遥控器软件（会抢占蓝牙 BLE 连接）。
- 确认在「输入法集成」顶部卡片已点击 **「一键启用内置语音输入法」**（徽章显示绿色「内置模式已启用」）。
</details>

<details>
<summary><b>2. 语音键好用，但方向键 / 返回键 / 主页键没反应？</b></summary>

- Chromecast 遥控器的部分普通按键在 Windows 上依赖 `BthPort ETW` 捕获。
- 请右键 `RemoteBuddy.App.exe` 选择 **「以管理员身份运行」**，并在左侧 **「🛡️ 权限与驱动」** 页面按指引完成一次 BthPort 注册表写入，随后**重启蓝牙适配器或重启电脑一次**即可永久生效。
</details>

<details>
<summary><b>3. 千问服务提示连接失败怎么办？</b></summary>

- 首次启动 `start_server.exe` 加载 1.7B 模型需要约 10–20 秒，请稍等几秒再点「测试连通性」。
- 确认 `CapsWriter-Offline` 目录中 `config_server.py` 监听端口为默认的 `6016`（地址 `127.0.0.1` 或 `0.0.0.0`）。
- 如不想使用外部服务端，可直接点击 **「🧠 内置轻量 Whisper」** 预设并一键下载 190 MB 模型使用。
</details>

<details>
<summary><b>4. 如何自行从源码在 Windows 本地编译？</b></summary>

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（或运行 `winget install Microsoft.DotNet.SDK.10`），在仓库根目录打开 PowerShell 执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-chromecast-voice-ime.ps1
```

构建完成后会在 `dist\ChromecastVoiceIME-win-x64.zip` 生成独立免安装绿色包。
</details>

---

## 六、致谢与开源协议

本项目基于以下优秀开源项目构建，并严格遵循 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源：

- [zfdang/remote-buddy-windows](https://github.com/zfdang/remote-buddy-windows) — 蓝牙遥控器 BLE ATVV 协议、BthPort ETW 捕获与按键映射框架
- [Whisper.net](https://github.com/sandrohanea/whisper.net) & [whisper.cpp](https://github.com/ggml-org/whisper.cpp) — 进程内离线语音大模型推理引擎
- [CapsWriter-Offline](https://github.com/HaujetZhao/CapsWriter-Offline) & Qwen3-ASR — 高准确率本机离线语音识别服务端生态

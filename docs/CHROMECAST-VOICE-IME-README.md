# Chromecast AI Voice IME（Windows 千问 Qwen3-ASR 大模型一体化语音输入法）

基于开源项目 `zfdang/remote-buddy-windows`（GPL-3.0）深度改造，将 **Chromecast 语音遥控器（G9N9N）蓝牙连接器、全按键映射、千问 `Qwen3-ASR-1.7B` 本机大模型直连与托管、可选 DeepSeek/MiniMax/Ollama 润色、自动无痕粘贴上屏** 整合进同一个 Windows 绿色程序中。

## 核心特性

- **首推千问 `Qwen3-ASR-1.7B` 本机纯离线识别（默认启用）**：
  - 蓝牙 BLE ATVV 解码的 16 kHz PCM 音频**走内存直通**本机 `ws://127.0.0.1:6016`（千问 `Qwen3-ASR-1.7B`），**彻底免装 `VB-Audio Virtual Cable`、无需再运行 CapsWriter Client、无需配置 `Right Alt` 热键**。
  - **自动静默托管服务端**：默认自动查找 `D:\tools\CapsWriter-Offline\start_server.exe`（或新电脑上放在本程序同级 `qwen3-asr-server\start_server.exe`），无黑框后台自动拉起，开机只需开这一个程序。
- **内置轻量离线 Whisper 备用引擎（`Whisper.net 1.9.6`）**：若在某台新电脑上不想拷贝 2 GB 的千问模型，可一键切至内置 Whisper（支持国内镜像一键下载 `ggml-small-q5_1.bin` ~190 MB）。
- **可选大模型润色（断网自动兜底原文）**：
  - **纯离线极速直出**（默认）：千问 `Qwen3-ASR-1.7B` + 本地零延迟去口语语气词正则；
  - **DeepSeek / MiniMax / 241 Ollama 润色预设**：一键填入端点与模型，若断网或超时自动无缝回退上屏千问原文，绝不丢字。

---

## 快速上手（3 步）

1. **蓝牙配对 Chromecast 遥控器（G9N9N）**：
   - 长按遥控器 **返回键 + 主页键** 3–5 秒至白灯快闪 → Windows 设置 → 蓝牙 → 添加 `Chromecast Remote`。
2. **解压运行**：
   - 解压 `ChromecastVoiceIME-win-x64.zip`，首次右键 `RemoteBuddy.App.exe` → **以管理员身份运行**（启用 Windows `BthPort ETW` 完整捕获全部实体按键）。
   - *若是全新 Windows 电脑想用千问 `Qwen3-ASR-1.7B`*：把旧 PC 的 `D:\tools\CapsWriter-Offline`（含 `start_server.exe` 和 `models\Qwen3-ASR\Qwen3-ASR-1.7B`）整个拷进本程序同级目录并改名为 `qwen3-asr-server\`，本程序会自动识别并静默启动。
3. **一键启用千问语音输入**：
   - 进入左侧 **「🎙️ 输入法集成」** → 顶部 **「内置大模型语音输入法」** 卡片：
     - 默认已是 **⭐ 本机千问 Qwen3-ASR-1.7B 服务**，点击 **「🚀 静默启动千问服务」**（如已开可跳过）→ 点 **「测试连通性」** → 点 **「一键启用内置语音输入法」**；
     - 回到任意窗口，按 Chromecast 语音键说话即可自动打字上屏！

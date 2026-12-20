# Chromecast AI Voice IME（Windows 本地大模型一体化语音输入法）

基于开源项目 `zfdang/remote-buddy-windows`（GPL-3.0）深度改造，将 **Chromecast 语音遥控器（G9N9N）蓝牙连接器、全按键映射、内置本地离线语音大模型（Whisper.net）、可选 LLM 润色（DeepSeek / MiniMax / Ollama）与自动粘贴上屏** 整合进同一个 Windows 绿色程序中。

## 核心特性

- **100% 纯离线本地语音大模型（默认首选，断网可用）**：程序内置 `Whisper.net`（`whisper.cpp` 内核，自动优先 Vulkan GPU，无独显自动 CPU 流畅推理），直接加载程序 `models\ggml-*.bin` 模型，**免装 Python、免装 CapsWriter、免装 VB-CABLE 虚拟声卡**。
- **可选大模型智能润色（匹配你现有的 Key 与本机服务）**：
  - **纯本地离线**：内置本地语音大模型 + 本地零延迟去语气词正则（完全断网可用）；
  - **DeepSeek 润色预设**：本地离线语音识别 + `deepseek-chat` 润色纠错（断网/超时自动回退上屏原文，绝不丢字）；
  - **MiniMax 润色预设**：本地离线语音识别 + `MiniMax-M3.1-Flash`（填 `sk-cp-` Key）；
  - **旧 PC 极速复用**：直连本机 `CapsWriter-Offline`（`ws://127.0.0.1:6016`, `Qwen3-ASR-1.7B`）+ `241 Ollama`（`qwen3.5:2b`）。
- **Chromecast 全按键映射**：内置 G9N9N 全部实体键可视化配置（单击/双击/长按、分应用自动切换），兼容小米 2 Pro（RC003）。

---

## 新 Windows 电脑 3 步开箱即用

1. **蓝牙配对 Chromecast 遥控器**：
   - 同时长按遥控器 **返回键 + 主页键** 3–5 秒至白灯快闪 → Windows 设置 → 蓝牙 → 添加 `Chromecast Remote`。
2. **启动程序**：
   - 解压绿色包，首次右键 `RemoteBuddy.App.exe` → **以管理员身份运行**（开启 Windows `BthPort ETW` 以完整捕获普通按键）。
3. **下载一次离线模型并一键启用**：
   - 打开左侧 **「🎙️ 输入法集成」** → 顶部 **「内置大模型语音输入法」** 卡片：
     - 默认已选中 **Whisper Small Q5_1（~190 MB，无独显流畅）**，点击 **「⬇ 一键下载模型（国内镜像）」**（或直接把 `ggml-*.bin` 拷入程序 `models\` 目录实现彻底断网部署）；
     - 如需 DeepSeek / MiniMax / Ollama 润色，点对应预设按钮并填入你的 Key；
     - 点击 **「测试连通性」** → **「一键启用内置语音输入法」** → 回到任意输入框，按 Chromecast 语音键说话即可自动识别上屏！

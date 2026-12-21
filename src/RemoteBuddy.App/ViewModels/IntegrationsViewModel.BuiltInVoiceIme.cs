// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RemoteBuddy.App.Services;
using RemoteBuddy.Core.InputTools;
using RemoteBuddy.Core.Localization;
using RemoteBuddy.Core.Models;
using RemoteBuddy.Core.VoiceIme;

namespace RemoteBuddy.App.ViewModels;

public sealed record BuiltInAsrProviderChoice(BuiltInAsrProvider Provider, string Label);

public partial class IntegrationsViewModel
{
    public event Action? BuiltInVoiceConfigChanged;

    internal IBuiltInVoiceImeService? BuiltInVoiceImeServiceForTest { get; set; }

    public IReadOnlyList<BuiltInAsrProviderChoice> BuiltInAsrProviderChoices =>
    [
        new(BuiltInAsrProvider.CapsWriterWebSocket, AppLocalization.Get("BuiltInIme_Provider_CapsWriter")),
        new(BuiltInAsrProvider.BuiltInLocalWhisper, AppLocalization.Get("BuiltInIme_Provider_LocalWhisper")),
        new(BuiltInAsrProvider.OpenAiCompatible, AppLocalization.Get("BuiltInIme_Provider_OpenAi"))
    ];

    public IReadOnlyList<BuiltInAsrProviderChoice> LocalAsrProviderChoices =>
    [
        new(BuiltInAsrProvider.CapsWriterWebSocket, AppLocalization.Get("BuiltInIme_Provider_CapsWriter")),
        new(BuiltInAsrProvider.BuiltInLocalWhisper, AppLocalization.Get("BuiltInIme_Provider_LocalWhisper"))
    ];

    public IReadOnlyList<LocalWhisperModelOption> LocalWhisperModelChoices => LocalWhisperModelManager.Catalog;

    public IReadOnlyList<VoiceShortcutOption> QuickVoiceShortcutOptions => OnboardingViewModel.VoiceShortcutOptions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSwitchImeTab))]
    [NotifyPropertyChangedFor(nameof(IsLocalAsrTab))]
    [NotifyPropertyChangedFor(nameof(IsCloudAsrTab))]
    [NotifyPropertyChangedFor(nameof(IsLlmPolishTab))]
    private int _activeIntegrationTab;

    public bool IsSwitchImeTab => ActiveIntegrationTab == 0;
    public bool IsLocalAsrTab => ActiveIntegrationTab == 1;
    public bool IsCloudAsrTab => ActiveIntegrationTab == 2;
    public bool IsLlmPolishTab => ActiveIntegrationTab == 3;

    [RelayCommand]
    public void SelectIntegrationTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out int idx) && idx is >= 0 and <= 3)
        {
            ActiveIntegrationTab = idx;
        }
    }

    // Local offline ASR provider selector (stays strictly CapsWriter or BuiltInLocalWhisper for the Local tab).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocalQwenSelected))]
    [NotifyPropertyChangedFor(nameof(IsLocalWhisperSelected))]
    [NotifyPropertyChangedFor(nameof(LocalAsrProviderGuideText))]
    private BuiltInAsrProvider _localAsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;

    public bool IsLocalQwenSelected => LocalAsrProvider == BuiltInAsrProvider.CapsWriterWebSocket;
    public bool IsLocalWhisperSelected => LocalAsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper;

    public string LocalAsrProviderGuideText => LocalAsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper
        ? "🧠 零门槛纯离线开箱即用：无需安装任何外部服务端，点击「一键下载模型（国内镜像）」下载约 190 MB 模型后即可永久断网使用，无独显笔记本也能流畅跑。"
        : "⭐ 中文与中英混说准确率最高（纯离线）：直连本机 ws://127.0.0.1:6016（千问 Qwen3-ASR-1.7B），支持无黑框自动静默托管启动。";

    partial void OnLocalAsrProviderChanged(BuiltInAsrProvider value)
    {
        if (_isLoadingBuiltInConfig) return;
        if (value is BuiltInAsrProvider.CapsWriterWebSocket or BuiltInAsrProvider.BuiltInLocalWhisper)
        {
            BuiltInAsrProvider = value;
        }
    }

    // Dedicated Cloud / Third-Party OpenAI-Compatible HTTP ASR fields (completely decoupled from local ASR).
    [ObservableProperty]
    private string _cloudAsrEndpoint = BuiltInVoiceImeConfig.DefaultOpenAiAsrEndpoint;

    [ObservableProperty]
    private string _cloudAsrModel = BuiltInVoiceImeConfig.DefaultOpenAiAsrModel;

    [ObservableProperty]
    private string _cloudAsrApiKey = string.Empty;

    public bool IsCloudAsrCurrentlyActive =>
        IsBuiltInLlmVoiceSelected && _config.Current.BuiltInVoiceIme?.AsrProvider == BuiltInAsrProvider.OpenAiCompatible;

    public bool IsLocalAsrCurrentlyActive =>
        IsBuiltInLlmVoiceSelected && _config.Current.BuiltInVoiceIme?.AsrProvider != BuiltInAsrProvider.OpenAiCompatible;

    public string LocalAsrStatusBadgeText => IsLocalAsrCurrentlyActive ? "本地离线引擎运行中" : "未启用本地引擎";
    public string CloudAsrStatusBadgeText => IsCloudAsrCurrentlyActive ? "公网/第三方接口运行中" : "未启用公网接口";

    [RelayCommand]
    public void OpenCapsWriterDownloadPage() => OpenUrlAction(AppLinks.CapsWriterReleasesUrl);

    [RelayCommand]
    public void FillGroqAsrPreset()
    {
        CloudAsrEndpoint = "https://api.groq.com/openai/v1/audio/transcriptions";
        CloudAsrModel = "whisper-large-v3-turbo";
        BuiltInFeedbackMessage = "已填充 Groq 云端 Whisper 接口（极速识别），请填入你的 Groq API Key 后点击「保存并启用公网接口」。";
    }

    [RelayCommand]
    public void FillSiliconFlowAsrPreset()
    {
        CloudAsrEndpoint = "https://api.siliconflow.cn/v1/audio/transcriptions";
        CloudAsrModel = "FunAudioLLM/SenseVoiceSmall";
        BuiltInFeedbackMessage = "已填充硅基流动 SenseVoiceSmall 接口，请填入已实名的硅基流动 API Key 后保存测试。";
    }

    [RelayCommand]
    public void FillSelfHostedOpenAiAsrPreset()
    {
        CloudAsrEndpoint = BuiltInVoiceImeConfig.DefaultOpenAiAsrEndpoint;
        CloudAsrModel = BuiltInVoiceImeConfig.DefaultOpenAiAsrModel;
        BuiltInFeedbackMessage = "已填充自建 OpenAI 兼容语音接口（如局域网 Speaches / Faster-Whisper / vLLM），按需修改 IP 与端口即可。";
    }

    [RelayCommand]
    public void ActivateLocalAsrVoice()
    {
        BuiltInAsrProvider = LocalAsrProvider;
        if (LocalAsrProvider == BuiltInAsrProvider.CapsWriterWebSocket)
        {
            if (string.IsNullOrWhiteSpace(BuiltInAsrEndpoint) ||
                BuiltInAsrEndpoint.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrEndpoint = BuiltInVoiceImeConfig.LocalCapsWriterEndpoint;
            }
            if (string.IsNullOrWhiteSpace(BuiltInAsrModel) ||
                string.Equals(BuiltInAsrModel.Trim(), BuiltInVoiceImeConfig.DefaultOpenAiAsrModel, StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrModel = BuiltInVoiceImeConfig.DefaultCapsWriterModel;
            }
        }
        ActivateBuiltInLlmVoice();
    }

    [RelayCommand]
    public void SaveLocalAsrConfig()
    {
        BuiltInAsrProvider = LocalAsrProvider;
        SaveBuiltInVoiceConfig();
    }

    [RelayCommand]
    public async Task TestLocalAsrConnectionAsync()
    {
        BuiltInAsrProvider = LocalAsrProvider;
        await TestBuiltInVoiceConnectionAsync();
    }

    [RelayCommand]
    public void ActivateCloudAsrVoice()
    {
        BuiltInAsrProvider = BuiltInAsrProvider.OpenAiCompatible;
        BuiltInAsrEndpoint = CloudAsrEndpoint;
        BuiltInAsrModel = CloudAsrModel;
        BuiltInAsrApiKey = CloudAsrApiKey;
        ActivateBuiltInLlmVoice();
    }

    [RelayCommand]
    public void SaveCloudAsrConfig()
    {
        BuiltInAsrProvider = BuiltInAsrProvider.OpenAiCompatible;
        BuiltInAsrEndpoint = CloudAsrEndpoint;
        BuiltInAsrModel = CloudAsrModel;
        BuiltInAsrApiKey = CloudAsrApiKey;
        SaveBuiltInVoiceConfig();
    }

    [RelayCommand]
    public async Task TestCloudAsrConnectionAsync()
    {
        BuiltInAsrProvider = BuiltInAsrProvider.OpenAiCompatible;
        BuiltInAsrEndpoint = CloudAsrEndpoint;
        BuiltInAsrModel = CloudAsrModel;
        BuiltInAsrApiKey = CloudAsrApiKey;
        await TestBuiltInVoiceConnectionAsync();
    }

    [ObservableProperty]
    private string _quickShortcutText = string.Empty;

    [ObservableProperty]
    private bool _quickIsClickToToggle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuickToolFeedback))]
    private string _quickToolFeedbackMessage = string.Empty;

    public bool HasQuickToolFeedback => !string.IsNullOrWhiteSpace(QuickToolFeedbackMessage);

    public IReadOnlyList<IntegrationToolCardViewModel> AllQuickSwitchTools =>
        StandardToolCards.Concat(FullWidthToolCards).ToList();

    public string CurrentEngineSummaryText
    {
        get
        {
            var cfg = BuildDraftBuiltInConfig();
            string asr = cfg.AsrProvider switch
            {
                BuiltInAsrProvider.CapsWriterWebSocket => $"千问 {cfg.AsrModel}（ws:// 内存直通）",
                BuiltInAsrProvider.BuiltInLocalWhisper => $"内置 Whisper（{LocalWhisperModelManager.GetOption(cfg.LocalModelId).DisplayName}）",
                _ => $"OpenAI 兼容 HTTP（{cfg.AsrModel}）"
            };
            string llm = cfg.LlmPolishEnabled ? $" + 润色（{cfg.LlmModel}）" : "（未开 LLM 润色）";
            return asr + llm;
        }
    }

    public bool IsBuiltInLlmVoiceSelected => SelectedTool == TargetInputTool.BuiltInLlmVoice;

    public string BuiltInStatusBadgeText => IsBuiltInLlmVoiceSelected
        ? AppLocalization.Get("BuiltInIme_Badge_Active")
        : AppLocalization.Get("BuiltInIme_Badge_Inactive");

    public string BuiltInEnableButtonText => IsBuiltInLlmVoiceSelected
        ? AppLocalization.Get("BuiltInIme_Btn_Enabled")
        : AppLocalization.Get("BuiltInIme_Btn_EnableNow");

    private bool _isLoadingBuiltInConfig;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCapsWriterProvider))]
    [NotifyPropertyChangedFor(nameof(IsLocalWhisperProvider))]
    [NotifyPropertyChangedFor(nameof(IsOpenAiAsrProvider))]
    [NotifyPropertyChangedFor(nameof(IsNetworkAsrProvider))]
    [NotifyPropertyChangedFor(nameof(BuiltInAsrProviderGuideText))]
    private BuiltInAsrProvider _builtInAsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;

    public bool IsCapsWriterProvider => BuiltInAsrProvider == BuiltInAsrProvider.CapsWriterWebSocket;
    public bool IsLocalWhisperProvider => BuiltInAsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper;
    public bool IsOpenAiAsrProvider => BuiltInAsrProvider == BuiltInAsrProvider.OpenAiCompatible;
    public bool IsNetworkAsrProvider => BuiltInAsrProvider != BuiltInAsrProvider.BuiltInLocalWhisper;

    public string BuiltInAsrProviderGuideText => BuiltInAsrProvider switch
    {
        BuiltInAsrProvider.CapsWriterWebSocket =>
            "⭐ 首推纯离线方案（中文与中英混说准确率最高）：直连本机 ws://127.0.0.1:6016（CapsWriter-Offline v2.6+ 千问 Qwen3-ASR-1.7B），无需填写 API Key。配置好上方 start_server.exe 路径即可无黑框静默自启。",
        BuiltInAsrProvider.BuiltInLocalWhisper =>
            "🧠 零外部依赖纯离线备用：程序内置 Whisper.net（CPU/Vulkan），点击「一键下载模型」通过国内镜像下载约 190 MB 模型后即可永久断网使用，适合无独显新电脑开箱即用。",
        BuiltInAsrProvider.OpenAiCompatible =>
            "🌐 自定义 OpenAI 兼容 HTTP 语音接口：地址需填 http(s)://.../v1/audio/transcriptions（不能填 ws://）。示例：自建 Speaches/Faster-Whisper（http://127.0.0.1:8000/v1/audio/transcriptions，模型 whisper-1）、Groq（https://api.groq.com/openai/v1/audio/transcriptions，模型 whisper-large-v3-turbo）或硅基流动（https://api.siliconflow.cn/v1/audio/transcriptions，模型 FunAudioLLM/SenseVoiceSmall）。",
        _ => string.Empty
    };

    public string BuiltInLlmGuideText =>
        "💡 可选大模型润色说明：勾选后可自动去口水话、纠错并优化标点，支持 DeepSeek、MiniMax 或局域网纯离线 Ollama（如 241 的 qwen3.5:2b）；断网或超时会自动回退输出语音识别原文，绝不丢字。";

    partial void OnBuiltInAsrProviderChanged(BuiltInAsrProvider value)
    {
        if (_isLoadingBuiltInConfig) return;

        string ep = (BuiltInAsrEndpoint ?? string.Empty).Trim();
        if (value == BuiltInAsrProvider.OpenAiCompatible)
        {
            if (string.IsNullOrEmpty(ep) ||
                ep.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
                ep.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrEndpoint = BuiltInVoiceImeConfig.DefaultOpenAiAsrEndpoint;
            }
            if (string.Equals(BuiltInAsrModel?.Trim(), BuiltInVoiceImeConfig.DefaultCapsWriterModel, StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrModel = BuiltInVoiceImeConfig.DefaultOpenAiAsrModel;
            }
        }
        else if (value == BuiltInAsrProvider.CapsWriterWebSocket)
        {
            if (string.IsNullOrEmpty(ep) ||
                ep.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                ep.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrEndpoint = BuiltInVoiceImeConfig.LocalCapsWriterEndpoint;
            }
            if (string.Equals(BuiltInAsrModel?.Trim(), BuiltInVoiceImeConfig.DefaultOpenAiAsrModel, StringComparison.OrdinalIgnoreCase))
            {
                BuiltInAsrModel = BuiltInVoiceImeConfig.DefaultCapsWriterModel;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapsWriterServerFileStatusText))]
    private string _builtInCapsWriterServerExePath = BuiltInVoiceImeConfig.DefaultCapsWriterServerExe;

    public string CapsWriterServerFileStatusText
    {
        get
        {
            var probe = new BuiltInVoiceImeConfig { CapsWriterServerExePath = BuiltInCapsWriterServerExePath };
            string? resolved = probe.ResolveCapsWriterServerExePath();
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return $"✅ 已找到千问服务端：{resolved}（已就绪，支持无黑框自动静默拉起）。";
            }
            return "⚠️ 未检测到 start_server.exe。说明：本程序绿色安装包（约 115 MB）未内置体积 ~2 GB 的 CapsWriter-Offline 与千问模型，不会自动下载安装；请从 GitHub 下载 CapsWriter-Offline v2.6+ 放到本程序同级 qwen3-asr-server\\ 目录，或点击「浏览...」指定本机已有路径。不想单独准备服务端可直接切换为「内置轻量 Whisper」。";
        }
    }

    [RelayCommand]
    public void BrowseCapsWriterServerExe()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 CapsWriter-Offline 服务端 (start_server.exe)",
            Filter = "CapsWriter 服务端 (start_server.exe)|start_server.exe|可执行文件 (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (!string.IsNullOrWhiteSpace(BuiltInCapsWriterServerExePath))
        {
            string? initialDir = Path.GetDirectoryName(BuiltInCapsWriterServerExePath);
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            {
                dialog.InitialDirectory = initialDir;
            }
        }
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            BuiltInCapsWriterServerExePath = dialog.FileName;
        }
    }

    [RelayCommand]
    public void QuickSelectTool(TargetInputTool tool)
    {
        var def = VoiceInputToolCatalog.Get(tool);
        _config.Update(app =>
        {
            app.InputTool.Tool = tool;
            app.InputTool.TriggerMode = def.DefaultTriggerMode;
            app.InputTool.Shortcut = def.DefaultShortcut;
        });
        QuickToolFeedbackMessage = $"已切换至「{def.GetDisplayName()}」（快捷键：{def.DefaultShortcut}）。";
        Reload();
        BuiltInVoiceConfigChanged?.Invoke();
    }

    [RelayCommand]
    public void ApplyQuickShortcutPreset(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return;
        QuickShortcutText = shortcut.Trim();
    }

    [RelayCommand]
    public void SaveQuickInputToolSettings()
    {
        string shortcut = (QuickShortcutText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(shortcut))
        {
            QuickToolFeedbackMessage = "请输入或选择一个有效快捷键。";
            return;
        }

        var mode = QuickIsClickToToggle ? VoiceTriggerMode.ClickToToggle : VoiceTriggerMode.HoldToTalk;
        _config.Update(app =>
        {
            app.InputTool.Shortcut = shortcut;
            app.InputTool.TriggerMode = mode;
        });
        QuickToolFeedbackMessage = $"已保存：快捷键 {shortcut}（{(QuickIsClickToToggle ? "点按切换" : "按住说话")}）。";
        Reload();
        BuiltInVoiceConfigChanged?.Invoke();
    }

    [ObservableProperty]
    private bool _builtInAutoStartCapsWriterServer = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalModelFileStatusText))]
    private string _builtInLocalModelId = LocalWhisperModelManager.DefaultModelId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocalModelFileStatusText))]
    private string _builtInLocalModelPath = string.Empty;

    public string LocalModelFileStatusText
    {
        get
        {
            string resolved = LocalWhisperModelManager.ResolveModelPath(BuiltInLocalModelPath, BuiltInLocalModelId);
            if (File.Exists(resolved))
            {
                double mb = new FileInfo(resolved).Length / (1024.0 * 1024.0);
                return AppLocalization.Format("BuiltInIme_LocalModel_ReadyFmt", Path.GetFileName(resolved), mb);
            }
            return AppLocalization.Format("BuiltInIme_LocalModel_MissingFmt", Path.GetFileName(resolved));
        }
    }

    [ObservableProperty]
    private string _builtInAsrEndpoint = BuiltInVoiceImeConfig.LocalCapsWriterEndpoint;

    [ObservableProperty]
    private string _builtInAsrApiKey = string.Empty;

    [ObservableProperty]
    private string _builtInAsrModel = BuiltInVoiceImeConfig.DefaultCapsWriterModel;

    [ObservableProperty]
    private string _builtInAsrLanguage = "zh";

    [ObservableProperty]
    private string _builtInHotwords = BuiltInVoiceImeConfig.DefaultHotwords;

    [ObservableProperty]
    private bool _builtInFilterFillerWords = true;

    [ObservableProperty]
    private bool _builtInLlmPolishEnabled;

    [ObservableProperty]
    private string _builtInLlmEndpoint = BuiltInVoiceImeConfig.LocalOllamaLlmEndpoint;

    [ObservableProperty]
    private string _builtInLlmApiKey = "ollama";

    [ObservableProperty]
    private string _builtInLlmModel = BuiltInVoiceImeConfig.LocalOllamaLlmModel;

    [ObservableProperty]
    private string _builtInLlmSystemPrompt = BuiltInVoiceImeConfig.DefaultPolishSystemPrompt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBuiltInFeedback))]
    private string _builtInFeedbackMessage = string.Empty;

    [ObservableProperty]
    private bool _isTestingBuiltInConnection;

    [ObservableProperty]
    private bool _isDownloadingLocalModel;

    [ObservableProperty]
    private bool _isStartingCapsWriterServer;

    public bool HasBuiltInFeedback => !string.IsNullOrWhiteSpace(BuiltInFeedbackMessage);

    private void LoadBuiltInVoiceImeFromConfig()
    {
        var cfg = (_config.Current.BuiltInVoiceIme ?? new BuiltInVoiceImeConfig()).Clone();
        cfg.Normalize();

        _isLoadingBuiltInConfig = true;
        try
        {
            BuiltInAsrProvider = cfg.AsrProvider;
            if (cfg.AsrProvider is BuiltInAsrProvider.CapsWriterWebSocket or BuiltInAsrProvider.BuiltInLocalWhisper)
            {
                LocalAsrProvider = cfg.AsrProvider;
            }
            if (cfg.AsrProvider == BuiltInAsrProvider.OpenAiCompatible)
            {
                CloudAsrEndpoint = cfg.AsrEndpoint;
                CloudAsrModel = cfg.AsrModel;
                CloudAsrApiKey = cfg.AsrApiKey;
            }
            BuiltInCapsWriterServerExePath = cfg.CapsWriterServerExePath;
            BuiltInAutoStartCapsWriterServer = cfg.AutoStartCapsWriterServer;
            BuiltInLocalModelId = cfg.LocalModelId;
            BuiltInLocalModelPath = cfg.LocalModelPath;
            BuiltInAsrEndpoint = cfg.AsrEndpoint;
            BuiltInAsrApiKey = cfg.AsrApiKey;
            BuiltInAsrModel = cfg.AsrModel;
            BuiltInAsrLanguage = cfg.AsrLanguage;
            BuiltInHotwords = cfg.Hotwords;
            BuiltInFilterFillerWords = cfg.FilterFillerWordsLocally;
            BuiltInLlmPolishEnabled = cfg.LlmPolishEnabled;
            BuiltInLlmEndpoint = cfg.LlmEndpoint;
            BuiltInLlmApiKey = cfg.LlmApiKey;
            BuiltInLlmModel = cfg.LlmModel;
            BuiltInLlmSystemPrompt = cfg.LlmSystemPrompt;
        }
        finally
        {
            _isLoadingBuiltInConfig = false;
        }

        QuickShortcutText = _config.Current.InputTool.Shortcut ?? string.Empty;
        QuickIsClickToToggle = _config.Current.InputTool.TriggerMode == VoiceTriggerMode.ClickToToggle;

        OnPropertyChanged(nameof(BuiltInAsrProviderChoices));
        OnPropertyChanged(nameof(LocalAsrProviderChoices));
        OnPropertyChanged(nameof(LocalModelFileStatusText));
        OnPropertyChanged(nameof(CapsWriterServerFileStatusText));
        OnPropertyChanged(nameof(CurrentEngineSummaryText));
        OnPropertyChanged(nameof(AllQuickSwitchTools));
        OnPropertyChanged(nameof(IsBuiltInLlmVoiceSelected));
        OnPropertyChanged(nameof(IsLocalAsrCurrentlyActive));
        OnPropertyChanged(nameof(IsCloudAsrCurrentlyActive));
        OnPropertyChanged(nameof(LocalAsrStatusBadgeText));
        OnPropertyChanged(nameof(CloudAsrStatusBadgeText));
        OnPropertyChanged(nameof(BuiltInStatusBadgeText));
        OnPropertyChanged(nameof(BuiltInEnableButtonText));
    }

    private BuiltInVoiceImeConfig BuildDraftBuiltInConfig()
    {
        var cfg = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider,
            CapsWriterServerExePath = BuiltInCapsWriterServerExePath,
            AutoStartCapsWriterServer = BuiltInAutoStartCapsWriterServer,
            LocalModelId = BuiltInLocalModelId,
            LocalModelPath = BuiltInLocalModelPath,
            AsrEndpoint = BuiltInAsrEndpoint,
            AsrApiKey = BuiltInAsrApiKey,
            AsrModel = BuiltInAsrModel,
            AsrLanguage = BuiltInAsrLanguage,
            Hotwords = BuiltInHotwords,
            FilterFillerWordsLocally = BuiltInFilterFillerWords,
            LlmPolishEnabled = BuiltInLlmPolishEnabled,
            LlmEndpoint = BuiltInLlmEndpoint,
            LlmApiKey = BuiltInLlmApiKey,
            LlmModel = BuiltInLlmModel,
            LlmSystemPrompt = BuiltInLlmSystemPrompt
        };
        cfg.Normalize();
        return cfg;
    }

    [RelayCommand]
    public void ActivateBuiltInLlmVoice()
    {
        var cfg = BuildDraftBuiltInConfig();
        _config.Update(app =>
        {
            app.InputTool.Tool = TargetInputTool.BuiltInLlmVoice;
            app.InputTool.TriggerMode = VoiceTriggerMode.HoldToTalk;
            app.InputTool.Shortcut = "F24";
            app.BuiltInVoiceIme = cfg;
        });
        BuiltInFeedbackMessage = AppLocalization.Get("BuiltInIme_Feedback_Activated");
        Reload();
        BuiltInVoiceConfigChanged?.Invoke();
    }

    [RelayCommand]
    public void SaveBuiltInVoiceConfig()
    {
        var cfg = BuildDraftBuiltInConfig();
        _config.Update(app => app.BuiltInVoiceIme = cfg);
        BuiltInFeedbackMessage = AppLocalization.Get("BuiltInIme_Feedback_Saved");
        LoadBuiltInVoiceImeFromConfig();
        BuiltInVoiceConfigChanged?.Invoke();
    }

    [RelayCommand]
    public void ApplyQwen3AsrOfflinePreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyQwen3AsrOfflinePreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_Qwen3Offline"));
    }

    [RelayCommand]
    public void ApplyQwen3AsrDeepSeekPreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyQwen3AsrDeepSeekPreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_DeepSeek"));
    }

    [RelayCommand]
    public void ApplyQwen3AsrMiniMaxPreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyQwen3AsrMiniMaxPreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_MiniMax"));
    }

    [RelayCommand]
    public void ApplyBuiltInOfflinePreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyBuiltInOfflinePreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_Offline"));
    }

    [RelayCommand]
    public void FillDeepSeekLlmFields()
    {
        BuiltInLlmEndpoint = BuiltInVoiceImeConfig.DeepSeekLlmEndpoint;
        BuiltInLlmModel = BuiltInVoiceImeConfig.DeepSeekLlmModel;
        if (string.Equals(BuiltInLlmApiKey?.Trim(), "ollama", StringComparison.OrdinalIgnoreCase))
        {
            BuiltInLlmApiKey = string.Empty;
        }
        BuiltInFeedbackMessage = "已填充 DeepSeek 润色地址与模型，请填入 DeepSeek API Key 后点击保存配置。";
    }

    [RelayCommand]
    public void FillMiniMaxLlmFields()
    {
        BuiltInLlmEndpoint = BuiltInVoiceImeConfig.MiniMaxLlmEndpoint;
        BuiltInLlmModel = BuiltInVoiceImeConfig.MiniMaxLlmModel;
        if (string.Equals(BuiltInLlmApiKey?.Trim(), "ollama", StringComparison.OrdinalIgnoreCase))
        {
            BuiltInLlmApiKey = string.Empty;
        }
        BuiltInFeedbackMessage = "已填充 MiniMax 润色地址与模型，请填入 MiniMax API Key 后点击保存配置。";
    }

    [RelayCommand]
    public void FillOllamaLlmFields()
    {
        BuiltInLlmEndpoint = BuiltInVoiceImeConfig.LocalOllamaLlmEndpoint;
        BuiltInLlmModel = BuiltInVoiceImeConfig.LocalOllamaLlmModel;
        BuiltInLlmApiKey = "ollama";
        BuiltInFeedbackMessage = "已填充局域网 Ollama 纯离线润色配置，点击「测试连通性」验证后保存即可。";
    }

    private void ApplyPresetToFields(BuiltInVoiceImeConfig cfg, string message)
    {
        cfg.Normalize();
        _isLoadingBuiltInConfig = true;
        try
        {
            BuiltInAsrProvider = cfg.AsrProvider;
            if (cfg.AsrProvider is BuiltInAsrProvider.CapsWriterWebSocket or BuiltInAsrProvider.BuiltInLocalWhisper)
            {
                LocalAsrProvider = cfg.AsrProvider;
            }
            BuiltInLocalModelId = cfg.LocalModelId;
            BuiltInAsrEndpoint = cfg.AsrEndpoint;
            BuiltInAsrModel = cfg.AsrModel;
            BuiltInAsrLanguage = cfg.AsrLanguage;
            BuiltInFilterFillerWords = cfg.FilterFillerWordsLocally;
            BuiltInLlmPolishEnabled = cfg.LlmPolishEnabled;
            BuiltInLlmEndpoint = cfg.LlmEndpoint;
            BuiltInLlmApiKey = cfg.LlmApiKey;
            BuiltInLlmModel = cfg.LlmModel;
        }
        finally
        {
            _isLoadingBuiltInConfig = false;
        }
        OnPropertyChanged(nameof(LocalModelFileStatusText));
        BuiltInFeedbackMessage = message;
    }

    [RelayCommand]
    public async Task StartCapsWriterServerAsync()
    {
        if (IsStartingCapsWriterServer) return;
        IsStartingCapsWriterServer = true;
        BuiltInFeedbackMessage = AppLocalization.Get("BuiltInIme_StartingQwenServer");
        try
        {
            var cfg = BuildDraftBuiltInConfig();
            var (_, message) = await CapsWriterServerLauncher.EnsureRunningAsync(cfg, waitSeconds: 15);
            BuiltInFeedbackMessage = message;
        }
        catch (Exception ex)
        {
            BuiltInFeedbackMessage = ex.Message;
        }
        finally
        {
            IsStartingCapsWriterServer = false;
        }
    }

    [RelayCommand]
    public async Task DownloadLocalWhisperModelAsync()
    {
        if (IsDownloadingLocalModel) return;
        IsDownloadingLocalModel = true;
        try
        {
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                BuiltInFeedbackMessage = p.Status;
            });
            string savedPath = await LocalWhisperModelManager.DownloadModelAsync(
                BuiltInLocalModelId,
                string.IsNullOrWhiteSpace(BuiltInLocalModelPath) ? null : BuiltInLocalModelPath,
                progress);

            BuiltInLocalModelPath = savedPath;
            var cfg = BuildDraftBuiltInConfig();
            _config.Update(app => app.BuiltInVoiceIme = cfg);
            OnPropertyChanged(nameof(LocalModelFileStatusText));
            BuiltInFeedbackMessage = AppLocalization.Format("BuiltInIme_Download_DoneFmt", savedPath);
            BuiltInVoiceConfigChanged?.Invoke();
        }
        catch (Exception ex)
        {
            BuiltInFeedbackMessage = AppLocalization.Format("BuiltInIme_Download_FailedFmt", ex.Message);
        }
        finally
        {
            IsDownloadingLocalModel = false;
        }
    }

    [RelayCommand]
    public async Task TestBuiltInVoiceConnectionAsync()
    {
        if (IsTestingBuiltInConnection) return;
        IsTestingBuiltInConnection = true;
        BuiltInFeedbackMessage = AppLocalization.Get("BuiltInIme_Testing");
        try
        {
            var cfg = BuildDraftBuiltInConfig();
            using var fallbackService = BuiltInVoiceImeServiceForTest == null ? new BuiltInVoiceImeService() : null;
            var service = BuiltInVoiceImeServiceForTest ?? fallbackService!;
            var result = await service.TestConnectionAsync(cfg);
            string asrIcon = result.AsrOk ? "✓" : "✗";
            string llmIcon = result.LlmOk ? "✓" : "✗";
            BuiltInFeedbackMessage = $"ASR [{asrIcon}] {result.AsrMessage}\nLLM [{llmIcon}] {result.LlmMessage}";
        }
        catch (Exception ex)
        {
            BuiltInFeedbackMessage = ex.Message;
        }
        finally
        {
            IsTestingBuiltInConnection = false;
        }
    }
}

// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Core.VoiceIme;

public enum BuiltInAsrProvider
{
    CapsWriterWebSocket = 0,
    BuiltInLocalWhisper = 1,
    OpenAiCompatible = 2
}

public sealed class BuiltInVoiceImeConfig
{
    public const string DefaultHotwords =
        "Antigravity, Obsidian, Chromecast, CapsWriter, Qwen3-ASR, Gemini, DeepSeek, MiniMax, Ollama, GitHub, Markdown, Python, PowerShell, Windows, Linux, Docker, Vulkan, Proxmox, OpenWrt, Tailscale";

    public const string DefaultPolishSystemPrompt =
        "你是语音输入法文字校对引擎。请整理用户的语音识别原文：\n" +
        "1. 去除口头禅、重复卡顿和无意义语气词，修正同音错别字，补全准确标点。\n" +
        "2. 保持原意和口吻，将口语理顺为清晰自然的书面表达，不要扩写或编造内容。\n" +
        "3. 严禁输出任何解释、开场白或引号，只输出整理后的最终正文。";

    public const string LocalCapsWriterEndpoint = "ws://127.0.0.1:6016";
    public const string DefaultCapsWriterModel = "Qwen3-ASR-1.7B";
    public const string DefaultCapsWriterServerExe = @"D:\tools\CapsWriter-Offline\start_server.exe";

    public const string LocalOllamaLlmEndpoint = "http://192.168.10.241:11434/v1/chat/completions";
    public const string LocalOllamaLlmModel = "qwen3.5:2b";

    public const string DeepSeekLlmEndpoint = "https://api.deepseek.com/v1/chat/completions";
    public const string DeepSeekLlmModel = "deepseek-chat";

    public const string MiniMaxLlmEndpoint = "https://api.minimaxi.com/v1/chat/completions";
    public const string MiniMaxLlmModel = "MiniMax-M3.1-Flash";

    public const string DefaultOpenAiAsrEndpoint = "http://127.0.0.1:8000/v1/audio/transcriptions";
    public const string DefaultOpenAiAsrModel = "whisper-1";

    // Default to Qwen3-ASR-1.7B via local CapsWriter WebSocket for highest Chinese accuracy.
    public BuiltInAsrProvider AsrProvider { get; set; } = BuiltInAsrProvider.CapsWriterWebSocket;
    public string CapsWriterServerExePath { get; set; } = DefaultCapsWriterServerExe;
    public bool AutoStartCapsWriterServer { get; set; } = true;

    public string LocalModelId { get; set; } = LocalWhisperModelManager.DefaultModelId;
    public string LocalModelPath { get; set; } = string.Empty;

    public string AsrEndpoint { get; set; } = LocalCapsWriterEndpoint;
    public string AsrApiKey { get; set; } = string.Empty;
    public string AsrModel { get; set; } = DefaultCapsWriterModel;
    public string AsrLanguage { get; set; } = "zh";
    public string Hotwords { get; set; } = DefaultHotwords;

    public bool FilterFillerWordsLocally { get; set; } = true;

    public bool LlmPolishEnabled { get; set; } = false;
    public string LlmEndpoint { get; set; } = LocalOllamaLlmEndpoint;
    public string LlmApiKey { get; set; } = "ollama";
    public string LlmModel { get; set; } = LocalOllamaLlmModel;
    public string LlmSystemPrompt { get; set; } = DefaultPolishSystemPrompt;
    public int MinPolishLength { get; set; } = 6;
    public int RequestTimeoutSeconds { get; set; } = 30;

    public BuiltInVoiceImeConfig Clone() => new()
    {
        AsrProvider = AsrProvider,
        CapsWriterServerExePath = CapsWriterServerExePath,
        AutoStartCapsWriterServer = AutoStartCapsWriterServer,
        LocalModelId = LocalModelId,
        LocalModelPath = LocalModelPath,
        AsrEndpoint = AsrEndpoint,
        AsrApiKey = AsrApiKey,
        AsrModel = AsrModel,
        AsrLanguage = AsrLanguage,
        Hotwords = Hotwords,
        FilterFillerWordsLocally = FilterFillerWordsLocally,
        LlmPolishEnabled = LlmPolishEnabled,
        LlmEndpoint = LlmEndpoint,
        LlmApiKey = LlmApiKey,
        LlmModel = LlmModel,
        LlmSystemPrompt = LlmSystemPrompt,
        MinPolishLength = MinPolishLength,
        RequestTimeoutSeconds = RequestTimeoutSeconds
    };

    public void Normalize()
    {
        if (!Enum.IsDefined(AsrProvider))
            AsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;

        CapsWriterServerExePath = (CapsWriterServerExePath ?? string.Empty).Trim();
        var modelOpt = LocalWhisperModelManager.GetOption(LocalModelId);
        LocalModelId = modelOpt.Id;
        LocalModelPath = (LocalModelPath ?? string.Empty).Trim();

        AsrEndpoint = (AsrEndpoint ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(AsrEndpoint))
        {
            AsrEndpoint = AsrProvider == BuiltInAsrProvider.OpenAiCompatible
                ? DefaultOpenAiAsrEndpoint
                : LocalCapsWriterEndpoint;
        }
        AsrApiKey = (AsrApiKey ?? string.Empty).Trim();
        AsrModel = string.IsNullOrWhiteSpace(AsrModel)
            ? (AsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper ? modelOpt.FileName : DefaultCapsWriterModel)
            : AsrModel.Trim();
        AsrLanguage = string.IsNullOrWhiteSpace(AsrLanguage) ? "zh" : AsrLanguage.Trim();
        Hotwords ??= DefaultHotwords;

        LlmEndpoint = (LlmEndpoint ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(LlmEndpoint)) LlmEndpoint = LocalOllamaLlmEndpoint;
        LlmApiKey = (LlmApiKey ?? string.Empty).Trim();
        LlmModel = string.IsNullOrWhiteSpace(LlmModel) ? LocalOllamaLlmModel : LlmModel.Trim();
        LlmSystemPrompt = string.IsNullOrWhiteSpace(LlmSystemPrompt)
            ? DefaultPolishSystemPrompt
            : LlmSystemPrompt.Trim();
        MinPolishLength = Math.Clamp(MinPolishLength, 0, 200);
        RequestTimeoutSeconds = Math.Clamp(RequestTimeoutSeconds, 5, 120);
    }

    public string GetDisplayModelName() => AsrProvider switch
    {
        BuiltInAsrProvider.CapsWriterWebSocket => string.IsNullOrWhiteSpace(AsrModel) ? DefaultCapsWriterModel : AsrModel,
        BuiltInAsrProvider.BuiltInLocalWhisper => LocalWhisperModelManager.GetOption(LocalModelId).FileName,
        _ => string.IsNullOrWhiteSpace(AsrModel) ? DefaultOpenAiAsrModel : AsrModel
    };

    public string? ResolveCapsWriterServerExePath()
    {
        if (!string.IsNullOrWhiteSpace(CapsWriterServerExePath))
        {
            string expanded = Environment.ExpandEnvironmentVariables(CapsWriterServerExePath.Trim());
            if (File.Exists(expanded)) return expanded;
        }

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "qwen3-asr-server", "start_server.exe"),
            Path.Combine(AppContext.BaseDirectory, "CapsWriter-Offline", "start_server.exe"),
            DefaultCapsWriterServerExe
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public void ApplyQwen3AsrOfflinePreset()
    {
        AsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;
        AsrEndpoint = LocalCapsWriterEndpoint;
        AsrModel = DefaultCapsWriterModel;
        AsrLanguage = "zh";
        FilterFillerWordsLocally = true;
        LlmPolishEnabled = false;
        LlmEndpoint = LocalOllamaLlmEndpoint;
        LlmApiKey = "ollama";
        LlmModel = LocalOllamaLlmModel;
    }

    public void ApplyQwen3AsrDeepSeekPreset()
    {
        AsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;
        AsrEndpoint = LocalCapsWriterEndpoint;
        AsrModel = DefaultCapsWriterModel;
        AsrLanguage = "zh";
        FilterFillerWordsLocally = true;
        LlmPolishEnabled = true;
        LlmEndpoint = DeepSeekLlmEndpoint;
        LlmModel = DeepSeekLlmModel;
        if (string.Equals(LlmApiKey, "ollama", StringComparison.OrdinalIgnoreCase))
        {
            LlmApiKey = string.Empty;
        }
    }

    public void ApplyQwen3AsrMiniMaxPreset()
    {
        AsrProvider = BuiltInAsrProvider.CapsWriterWebSocket;
        AsrEndpoint = LocalCapsWriterEndpoint;
        AsrModel = DefaultCapsWriterModel;
        AsrLanguage = "zh";
        FilterFillerWordsLocally = true;
        LlmPolishEnabled = true;
        LlmEndpoint = MiniMaxLlmEndpoint;
        LlmModel = MiniMaxLlmModel;
        if (string.Equals(LlmApiKey, "ollama", StringComparison.OrdinalIgnoreCase))
        {
            LlmApiKey = string.Empty;
        }
    }

    public void ApplyBuiltInOfflinePreset()
    {
        AsrProvider = BuiltInAsrProvider.BuiltInLocalWhisper;
        var opt = LocalWhisperModelManager.GetOption(LocalModelId);
        AsrModel = opt.FileName;
        AsrLanguage = "zh";
        FilterFillerWordsLocally = true;
        LlmPolishEnabled = false;
    }
}

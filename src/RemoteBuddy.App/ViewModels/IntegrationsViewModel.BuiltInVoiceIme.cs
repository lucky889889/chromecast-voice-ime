// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        new(BuiltInAsrProvider.BuiltInLocalWhisper, AppLocalization.Get("BuiltInIme_Provider_LocalWhisper")),
        new(BuiltInAsrProvider.CapsWriterWebSocket, AppLocalization.Get("BuiltInIme_Provider_CapsWriter")),
        new(BuiltInAsrProvider.OpenAiCompatible, AppLocalization.Get("BuiltInIme_Provider_OpenAi"))
    ];

    public IReadOnlyList<LocalWhisperModelOption> LocalWhisperModelChoices => LocalWhisperModelManager.Catalog;

    public bool IsBuiltInLlmVoiceSelected => SelectedTool == TargetInputTool.BuiltInLlmVoice;

    public string BuiltInStatusBadgeText => IsBuiltInLlmVoiceSelected
        ? AppLocalization.Get("BuiltInIme_Badge_Active")
        : AppLocalization.Get("BuiltInIme_Badge_Inactive");

    public string BuiltInEnableButtonText => IsBuiltInLlmVoiceSelected
        ? AppLocalization.Get("BuiltInIme_Btn_Enabled")
        : AppLocalization.Get("BuiltInIme_Btn_EnableNow");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocalWhisperProvider))]
    [NotifyPropertyChangedFor(nameof(IsNetworkAsrProvider))]
    private BuiltInAsrProvider _builtInAsrProvider = BuiltInAsrProvider.BuiltInLocalWhisper;

    public bool IsLocalWhisperProvider => BuiltInAsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper;
    public bool IsNetworkAsrProvider => BuiltInAsrProvider != BuiltInAsrProvider.BuiltInLocalWhisper;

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
    private string _builtInAsrModel = "ggml-small-q5_1.bin";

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

    public bool HasBuiltInFeedback => !string.IsNullOrWhiteSpace(BuiltInFeedbackMessage);

    private void LoadBuiltInVoiceImeFromConfig()
    {
        var cfg = (_config.Current.BuiltInVoiceIme ?? new BuiltInVoiceImeConfig()).Clone();
        cfg.Normalize();

        BuiltInAsrProvider = cfg.AsrProvider;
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

        OnPropertyChanged(nameof(BuiltInAsrProviderChoices));
        OnPropertyChanged(nameof(LocalModelFileStatusText));
        OnPropertyChanged(nameof(IsBuiltInLlmVoiceSelected));
        OnPropertyChanged(nameof(BuiltInStatusBadgeText));
        OnPropertyChanged(nameof(BuiltInEnableButtonText));
    }

    private BuiltInVoiceImeConfig BuildDraftBuiltInConfig()
    {
        var cfg = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider,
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
    public void ApplyBuiltInOfflinePreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyBuiltInOfflinePreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_Offline"));
    }

    [RelayCommand]
    public void ApplyDeepSeekPolishPreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyDeepSeekPolishPreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_DeepSeek"));
    }

    [RelayCommand]
    public void ApplyMiniMaxPolishPreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyMiniMaxPolishPreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_MiniMax"));
    }

    [RelayCommand]
    public void ApplyLocalCapsWriterPreset()
    {
        var cfg = BuildDraftBuiltInConfig();
        cfg.ApplyLocalCapsWriterPreset();
        ApplyPresetToFields(cfg, AppLocalization.Get("BuiltInIme_PresetApplied_LocalCapsWriter"));
    }

    private void ApplyPresetToFields(BuiltInVoiceImeConfig cfg, string message)
    {
        cfg.Normalize();
        BuiltInAsrProvider = cfg.AsrProvider;
        BuiltInLocalModelId = cfg.LocalModelId;
        BuiltInAsrEndpoint = cfg.AsrEndpoint;
        BuiltInAsrModel = cfg.AsrModel;
        BuiltInAsrLanguage = cfg.AsrLanguage;
        BuiltInFilterFillerWords = cfg.FilterFillerWordsLocally;
        BuiltInLlmPolishEnabled = cfg.LlmPolishEnabled;
        BuiltInLlmEndpoint = cfg.LlmEndpoint;
        BuiltInLlmApiKey = cfg.LlmApiKey;
        BuiltInLlmModel = cfg.LlmModel;
        OnPropertyChanged(nameof(LocalModelFileStatusText));
        BuiltInFeedbackMessage = message;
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

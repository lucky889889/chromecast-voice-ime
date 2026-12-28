// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.App.Services;
using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.Localization;
using RemoteBuddy.Core.Models;
using RemoteBuddy.Core.VoiceIme;
using RemoteBuddy.Platform.Windows.Input;
using RemoteBuddy.Platform.Windows.VoiceIme;

namespace RemoteBuddy.App.ViewModels;

public partial class MainViewModel
{
    private readonly BuiltInVoiceAudioBuffer _builtInVoiceBuffer = new();
    private readonly BuiltInVoiceImeService _defaultBuiltInVoiceService =
        new(localWhisper: new LocalWhisperNetTranscriber(), ownsLocalWhisper: true);
    private IBuiltInVoiceImeService? _builtInVoiceImeServiceOverride;
    private CancellationTokenSource? _builtInVoiceProcessingCts;

    internal IBuiltInVoiceImeService BuiltInVoiceImeServiceForTest
    {
        get => _builtInVoiceImeServiceOverride ?? _defaultBuiltInVoiceService;
        set
        {
            _builtInVoiceImeServiceOverride = value;
            if (IntegrationsVm != null)
            {
                IntegrationsVm.BuiltInVoiceImeServiceForTest = value;
            }
        }
    }

    internal Task PendingBuiltInVoiceTaskForTest { get; private set; } = Task.CompletedTask;
    internal Func<string, bool> SendUnicodeTextFallbackForTest { get; set; } = NativeInputSender.SendUnicodeTextForVoice;

    internal void SyncBuiltInVoiceAudioMode()
    {
        IntegrationsVm.BuiltInVoiceImeServiceForTest = BuiltInVoiceImeServiceForTest;
        bool useBuiltIn = _configService.Current.InputTool.IsBuiltInLlmVoice;
        _bluetoothManager.BypassVirtualAudioOutput = useBuiltIn;

        if (useBuiltIn &&
            _configService.Current.BuiltInVoiceIme is { AsrProvider: BuiltInAsrProvider.CapsWriterWebSocket, AutoStartCapsWriterServer: true } cfg)
        {
            var snapshot = cfg.Clone();
            _ = Task.Run(() => CapsWriterServerLauncher.EnsureRunningAsync(snapshot, waitSeconds: 4));
        }
    }

    private void OnBuiltInVoiceConfigChanged()
    {
        SyncBuiltInVoiceAudioMode();
        UpdateUsbKeyboardRequirement();
        UpdateVoiceKeyGuard();
        GeneralVm.RefreshState();
        if (_configService.Current.InputTool.IsBuiltInLlmVoice && _activeWarningKind == WarningKind.Audio)
        {
            DismissWarningBanner();
        }
    }

    private void OnPcmAudioReceived(ulong address, short[] samples, int count)
    {
        if (_disposed || count <= 0) return;
        if (!_builtInVoiceBuffer.IsActive) return;

        ulong activeAddr;
        lock (_voiceLifecycleLock)
        {
            activeAddr = _activeVoiceSession?.DeviceAddress ?? 0;
        }
        if (activeAddr != 0 && address != 0 && activeAddr != address) return;

        var span = samples.AsSpan(0, Math.Min(count, samples.Length));
        _builtInVoiceBuffer.Append(span);
        ActionFeedbackCenter.UpdateVoiceLevel(ComputeNormalizedVoiceLevel(span));
    }

    internal static float ComputeNormalizedVoiceLevel(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0f;
        double sumSquares = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double s = samples[i] / 32768.0;
            sumSquares += s * s;
        }
        float rms = (float)Math.Sqrt(sumSquares / samples.Length);
        // Boost typical speech RMS (~0.02..0.20) with gentle non-linear curve for responsive waveform bars.
        float boosted = Math.Clamp(rms * 5.2f, 0f, 1f);
        return MathF.Pow(boosted, 0.65f);
    }

    internal static string BuildBuiltInVoiceFeedbackTitle(BuiltInVoiceImeConfig config)
    {
        string baseName = AppLocalization.Get("BuiltInIme_Feedback_Name");
        string engineLabel = config.AsrProvider switch
        {
            BuiltInAsrProvider.CapsWriterWebSocket =>
                string.IsNullOrWhiteSpace(config.AsrModel) ? "Qwen3-ASR" : config.AsrModel.Trim(),
            BuiltInAsrProvider.BuiltInLocalWhisper =>
                "Whisper",
            BuiltInAsrProvider.OpenAiCompatible =>
                string.IsNullOrWhiteSpace(config.AsrModel) ? "OpenAI ASR" : config.AsrModel.Trim(),
            _ => string.Empty
        };

        if (config.LlmPolishEnabled)
        {
            string polishLabel = config.LlmEndpoint.Contains("deepseek", StringComparison.OrdinalIgnoreCase)
                ? "DeepSeek"
                : config.LlmEndpoint.Contains("minimax", StringComparison.OrdinalIgnoreCase)
                    ? "MiniMax"
                    : config.LlmEndpoint.Contains("11434", StringComparison.OrdinalIgnoreCase)
                        ? "Ollama"
                        : "LLM";
            engineLabel = string.IsNullOrEmpty(engineLabel) ? polishLabel : $"{engineLabel} + {polishLabel}";
        }

        return string.IsNullOrEmpty(engineLabel) ? baseName : $"{baseName} · {engineLabel}";
    }

    private void BeginBuiltInVoiceCapture(ActiveVoiceSession session)
    {
        _builtInVoiceProcessingCts?.Cancel();
        _builtInVoiceProcessingCts?.Dispose();
        _builtInVoiceProcessingCts = null;

        _builtInVoiceBuffer.Begin();
        ActionFeedbackCenter.UpdateVoiceLevel(0f);
        session.ReleaseAudio?.Invoke();
        SetActiveVoiceSession(session with { ShortcutSent = true });

        if (ActiveOnboardingVm is { CurrentWizardStep: WizardStep.TranscriptionVerify } activeOnboarding)
        {
            activeOnboarding.RecordVoiceShortcutDispatch(true, null);
        }

        string title = BuildBuiltInVoiceFeedbackTitle(_configService.Current.BuiltInVoiceIme);
        ActionFeedbackCenter.RecordStatus(
            actionId: "builtin_voice_ime",
            actionName: title,
            message: AppLocalization.Get("BuiltInIme_Status_Listening"),
            visualMode: ActionFeedbackVisualMode.VoiceListening,
            durationOverride: TimeSpan.FromMinutes(5));

        AppLogger.Info($"Built-in LLM voice capture started: addr=0x{session.DeviceAddress:X12}", "MainViewModel");
    }

    private void CompleteBuiltInVoiceCapture(ActiveVoiceSession session)
    {
        ActionFeedbackCenter.UpdateVoiceLevel(0f);
        short[] pcmSamples = _builtInVoiceBuffer.CompleteAndTakeSamples();
        if (pcmSamples.Length == 0)
        {
            ActionFeedbackCenter.Dismiss();
            AppLogger.Info("Built-in LLM voice capture ended with no audio samples.", "MainViewModel");
            return;
        }

        double durationSec = (double)pcmSamples.Length / BuiltInVoiceAudioBuffer.SampleRate;
        AppLogger.Info($"Built-in LLM voice capture ended: {pcmSamples.Length} samples ({durationSec:F2}s)", "MainViewModel");

        var configSnapshot = _configService.Current.BuiltInVoiceIme.Clone();
        _builtInVoiceProcessingCts?.Cancel();
        _builtInVoiceProcessingCts?.Dispose();
        var cts = new CancellationTokenSource();
        _builtInVoiceProcessingCts = cts;

        PendingBuiltInVoiceTaskForTest = ProcessBuiltInVoiceAsync(pcmSamples, configSnapshot, cts.Token);
    }

    private async Task ProcessBuiltInVoiceAsync(short[] pcmSamples, BuiltInVoiceImeConfig config, CancellationToken cancellationToken)
    {
        string actionName = BuildBuiltInVoiceFeedbackTitle(config);
        TimeSpan processingDuration = TimeSpan.FromSeconds(Math.Max(15, config.RequestTimeoutSeconds + 5));
        try
        {
            var result = await BuiltInVoiceImeServiceForTest.ProcessAudioAsync(
                pcmSamples,
                config,
                stage => RunOnUi(() =>
                {
                    if (_disposed || cancellationToken.IsCancellationRequested) return;
                    string msgKey = stage == BuiltInVoiceStage.Polishing
                        ? "BuiltInIme_Status_Polishing"
                        : "BuiltInIme_Status_Transcribing";
                    ActionFeedbackCenter.RecordStatus(
                        "builtin_voice_ime",
                        actionName,
                        AppLocalization.Get(msgKey),
                        visualMode: ActionFeedbackVisualMode.VoiceProcessing,
                        durationOverride: processingDuration);
                }),
                cancellationToken).ConfigureAwait(false);

            if (_disposed || cancellationToken.IsCancellationRequested) return;

            RunOnUi(() =>
            {
                if (_disposed || cancellationToken.IsCancellationRequested) return;

                if (!result.Success || string.IsNullOrWhiteSpace(result.FinalText))
                {
                    string err = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? AppLocalization.Get("BuiltInIme_Error_Empty")
                        : result.ErrorMessage;
                    bool isBenignSilence =
                        err.Contains("已忽略", StringComparison.Ordinal) ||
                        err.Contains("未识别到有效语音", StringComparison.Ordinal);
                    if (isBenignSilence)
                    {
                        ActionFeedbackCenter.RecordStatus(
                            "builtin_voice_ime",
                            actionName,
                            err,
                            durationOverride: TimeSpan.FromSeconds(1.5));
                    }
                    else
                    {
                        ActionFeedbackCenter.RecordFailure("builtin_voice_ime", actionName, err);
                    }
                    return;
                }

                bool inserted = CommonPhraseInserterForTest.InsertText(result.FinalText);
                string insertMethod = "clipboard";
                if (!inserted)
                {
                    AppLogger.Info(
                        "Clipboard paste insertion returned false (clipboard likely holds a screenshot/file or is busy); falling back to direct Unicode SendInput.",
                        "MainViewModel");
                    inserted = SendUnicodeTextFallbackForTest(result.FinalText);
                    insertMethod = "unicode_sendinput";
                }

                if (!inserted)
                {
                    ActionFeedbackCenter.RecordFailure(
                        "builtin_voice_ime",
                        actionName,
                        AppLocalization.Get("BuiltInIme_Error_InsertFailed"));
                    return;
                }

                AppLogger.Info(
                    $"Built-in LLM voice inserted {result.FinalText.Length} chars (method={insertMethod}, polished={result.WasPolished})",
                    "MainViewModel");

                if (!string.IsNullOrWhiteSpace(result.WarningMessage))
                {
                    ActionFeedbackCenter.RecordStatus(
                        "builtin_voice_ime",
                        actionName,
                        result.WarningMessage,
                        durationOverride: TimeSpan.FromSeconds(2.5));
                }
                else
                {
                    // Dismiss the floating waveform HUD immediately once text is pasted so it never covers the input box.
                    ActionFeedbackCenter.Dismiss();
                }
            });
        }
        catch (OperationCanceledException)
        {
            AppLogger.Debug("Built-in LLM voice transcription canceled by a newer session.", "MainViewModel");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Built-in LLM voice pipeline threw unexpectedly", ex, "MainViewModel");
            RunOnUi(() =>
            {
                if (_disposed) return;
                ActionFeedbackCenter.RecordFailure("builtin_voice_ime", actionName, ex.Message);
            });
        }
    }

    private void DisposeBuiltInVoiceIme()
    {
        _builtInVoiceBuffer.Cancel();
        _builtInVoiceProcessingCts?.Cancel();
        _builtInVoiceProcessingCts?.Dispose();
        _builtInVoiceProcessingCts = null;
        _defaultBuiltInVoiceService.Dispose();
    }
}

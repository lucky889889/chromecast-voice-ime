// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.Localization;
using RemoteBuddy.Core.Models;
using RemoteBuddy.Core.VoiceIme;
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

        _builtInVoiceBuffer.Append(samples.AsSpan(0, Math.Min(count, samples.Length)));
    }

    private void BeginBuiltInVoiceCapture(ActiveVoiceSession session)
    {
        _builtInVoiceProcessingCts?.Cancel();
        _builtInVoiceProcessingCts?.Dispose();
        _builtInVoiceProcessingCts = null;

        _builtInVoiceBuffer.Begin();
        session.ReleaseAudio?.Invoke();
        SetActiveVoiceSession(session with { ShortcutSent = true });

        if (ActiveOnboardingVm is { CurrentWizardStep: WizardStep.TranscriptionVerify } activeOnboarding)
        {
            activeOnboarding.RecordVoiceShortcutDispatch(true, null);
        }

        ActionFeedbackCenter.RecordStatus(
            actionId: "builtin_voice_ime",
            actionName: AppLocalization.Get("BuiltInIme_Feedback_Name"),
            message: AppLocalization.Get("BuiltInIme_Status_Listening"));

        AppLogger.Info($"Built-in LLM voice capture started: addr=0x{session.DeviceAddress:X12}", "MainViewModel");
    }

    private void CompleteBuiltInVoiceCapture(ActiveVoiceSession session)
    {
        short[] pcmSamples = _builtInVoiceBuffer.CompleteAndTakeSamples();
        if (pcmSamples.Length == 0)
        {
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
        string actionName = AppLocalization.Get("BuiltInIme_Feedback_Name");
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
                    ActionFeedbackCenter.RecordStatus("builtin_voice_ime", actionName, AppLocalization.Get(msgKey));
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
                    ActionFeedbackCenter.RecordFailure("builtin_voice_ime", actionName, err);
                    return;
                }

                bool inserted = CommonPhraseInserterForTest.InsertText(result.FinalText);
                if (!inserted)
                {
                    ActionFeedbackCenter.RecordFailure(
                        "builtin_voice_ime",
                        actionName,
                        AppLocalization.Get("BuiltInIme_Error_InsertFailed"));
                    return;
                }

                AppLogger.Info(
                    $"Built-in LLM voice inserted {result.FinalText.Length} chars (polished={result.WasPolished})",
                    "MainViewModel");

                if (!string.IsNullOrWhiteSpace(result.WarningMessage))
                {
                    ActionFeedbackCenter.RecordStatus("builtin_voice_ime", actionName, result.WarningMessage);
                }
                else
                {
                    string doneMessage = result.WasPolished
                        ? AppLocalization.Format("BuiltInIme_Status_InsertedPolishedFmt", result.FinalText.Length)
                        : AppLocalization.Format("BuiltInIme_Status_InsertedRawFmt", result.FinalText.Length);
                    ActionFeedbackCenter.RecordStatus("builtin_voice_ime", actionName, doneMessage);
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

// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using RemoteBuddy.App.Services;
using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Core.Bluetooth;
using RemoteBuddy.Core.Config;
using RemoteBuddy.Core.Models;
using RemoteBuddy.Core.VoiceIme;
using Xunit;

namespace RemoteBuddy.Tests;

public sealed class BuiltInVoiceImeTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }

    private sealed class StubLocalWhisperTranscriber(string transcript) : ILocalWhisperTranscriber
    {
        public int ReceivedSampleCount { get; private set; }
        public string? LastModelPath { get; private set; }

        public Task<string> TranscribeAsync(
            short[] pcm16Samples,
            string modelPath,
            string language,
            string prompt,
            CancellationToken cancellationToken = default)
        {
            ReceivedSampleCount = pcm16Samples.Length;
            LastModelPath = modelPath;
            return Task.FromResult(transcript);
        }

        public Task<(bool Ok, string Message)> VerifyModelAsync(string modelPath, CancellationToken cancellationToken = default) =>
            Task.FromResult((true, $"Ready: {modelPath}"));

        public void Dispose() { }
    }

    private sealed class FakeBluetoothManager : IBluetoothManager
    {
        public bool IsScanning => false;
        public bool IsConnected => true;
        public bool IsReady => true;
        public bool IsStreaming { get; private set; }
        public float CurrentGain { get; set; } = RemoteDevice.DefaultMicrophoneGain;
        public BluetoothSessionState SessionState => IsStreaming ? BluetoothSessionState.Streaming : BluetoothSessionState.Idle;
        public string ConnectedDeviceName => "Chromecast Remote";
        public ulong ConnectedDeviceAddress => 0x112233445566UL;
        public Guid? ConnectedDeviceContainerId => null;
        public RemoteDeviceInformation? ConnectedDeviceInformation => null;
        public G9N9NVoiceButtonMode VoiceButtonMode { get; set; } = G9N9NVoiceButtonMode.SmartToggle;
        public bool BypassVirtualAudioOutput { get; set; }

#pragma warning disable CS0067
        public event Action<RemoteDevice>? DeviceDiscovered;
        public event Action<ulong, bool, string>? ConnectionStatusChanged;
        public event Action<ulong>? ConnectedDeviceInformationChanged;
        public event Action<ulong, float>? AudioLevelChanged;
        public event Action<ulong, short[], int>? PcmAudioReceived;
        public event Action<ulong>? VoiceButtonPressed;
        public event Action<ulong>? VoiceSessionStarted;
        public event Action<ulong>? VoiceSessionEnded;
#pragma warning restore CS0067

        public void EmitSession(short[] samples)
        {
            IsStreaming = true;
            VoiceSessionStarted?.Invoke(ConnectedDeviceAddress);
            PcmAudioReceived?.Invoke(ConnectedDeviceAddress, samples, samples.Length);
            IsStreaming = false;
            VoiceSessionEnded?.Invoke(ConnectedDeviceAddress);
        }

        public void StartScanning() { }
        public void StopScanning() { }
        public Task DiscoverPairedRemotesAsync() => Task.CompletedTask;
        public void StartScan() { }
        public void StopScan() { }
        public Task<bool> ConnectAsync(ulong bluetoothAddress) => Task.FromResult(true);
        public void Disconnect() { }
        public Task<bool> StartVoiceSessionAsync() => Task.FromResult(true);
        public Task<bool> StopVoiceSessionAsync() => Task.FromResult(true);
        public void Dispose() { }
    }

    private sealed class RecordingPhraseInserter : ICommonPhraseInserter
    {
        public List<string> InsertedTexts { get; } = [];
        public CommonPhraseTarget? CaptureTarget() => null;
        public bool IsTargetActive(CommonPhraseTarget target) => true;
        public bool InsertText(string text, CommonPhraseTarget? expectedTarget = null)
        {
            InsertedTexts.Add(text);
            return true;
        }
        public void RestorePendingClipboard() { }
    }

    private sealed class StubBuiltInVoiceService(BuiltInVoiceResult result) : IBuiltInVoiceImeService
    {
        public int ReceivedSampleCount { get; private set; }

        public Task<BuiltInVoiceResult> ProcessAudioAsync(
            short[] pcm16Samples,
            BuiltInVoiceImeConfig config,
            Action<BuiltInVoiceStage>? onStageChanged = null,
            CancellationToken cancellationToken = default)
        {
            ReceivedSampleCount = pcm16Samples.Length;
            onStageChanged?.Invoke(BuiltInVoiceStage.Transcribing);
            return Task.FromResult(result);
        }

        public Task<BuiltInVoiceConnectionTestResult> TestConnectionAsync(
            BuiltInVoiceImeConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BuiltInVoiceConnectionTestResult(true, "OK", true, "OK"));

        public void Dispose() { }
    }

    [Fact]
    public void WavEncoder_WritesValidRiffHeaderAndFloat32Conversion()
    {
        short[] samples = [0, 16384, -16384, short.MaxValue];
        byte[] wav = WavEncoder.EncodePcm16ToWav(samples, 16000);

        Assert.Equal(44 + samples.Length * 2, wav.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(samples.Length * 2, BitConverter.ToInt32(wav, 40));

        byte[] floats = WavEncoder.EncodePcm16ToFloat32Bytes(samples);
        Assert.Equal(samples.Length * 4, floats.Length);
        Assert.Equal(0f, BitConverter.ToSingle(floats, 0), 5);
        Assert.Equal(0.5f, BitConverter.ToSingle(floats, 4), 5);
        Assert.Equal(-0.5f, BitConverter.ToSingle(floats, 8), 5);
    }

    [Fact]
    public void FillerWordFilter_StripsIsolatedSpokenFillers_WithoutBreakingNormalPhrases()
    {
        Assert.Equal("我们明天开会讨论方案。", FillerWordFilter.Clean("嗯，那个，我们明天开会讨论方案。"));
        Assert.Equal("这个功能，确实好用。", FillerWordFilter.Clean("这个功能，呃，确实好用，啊。"));
        Assert.Equal("嗯", FillerWordFilter.Clean("嗯"));
        Assert.Equal("那个软件还不错啊。", FillerWordFilter.Clean("那个软件还不错啊。"));
    }

    [Fact]
    public void AudioBuffer_AccumulatesAndResetsSafely()
    {
        var buffer = new BuiltInVoiceAudioBuffer();
        buffer.Append([1, 2, 3]);
        Assert.Empty(buffer.CompleteAndTakeSamples());

        buffer.Begin();
        buffer.Append([10, 20, 30]);
        buffer.Append([40, 50]);
        short[] taken = buffer.CompleteAndTakeSamples();

        Assert.Equal([10, 20, 30, 40, 50], taken);
        Assert.False(buffer.IsActive);
        Assert.Empty(buffer.CompleteAndTakeSamples());
    }

    private static short[] CreateSpeechSamples(int count = 8000, short amplitude = 3200)
    {
        short[] samples = new short[count];
        for (int i = 0; i < count; i++)
        {
            samples[i] = (short)(Math.Sin(i * 0.18) * amplitude);
        }
        return samples;
    }

    [Fact]
    public async Task BuiltInVoiceImeService_TranscribesPureOfflineWithLocalWhisperAndDeepSeekPolish()
    {
        var localWhisper = new StubLocalWhisperTranscriber("嗯，那个，打开 Obsidian 记一下今天的会议。");
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.ToString().EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"choices":[{"message":{"content":"<think>整理语气词</think>打开 Obsidian 记录今天的会议。"}}]}""",
                        Encoding.UTF8,
                        "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var service = new BuiltInVoiceImeService(httpClient, localWhisper: localWhisper);
        var config = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider.BuiltInLocalWhisper,
            LlmPolishEnabled = true,
            LlmEndpoint = BuiltInVoiceImeConfig.DeepSeekLlmEndpoint,
            LlmModel = BuiltInVoiceImeConfig.DeepSeekLlmModel,
            LlmApiKey = "sk-deepseek-test"
        };

        var stages = new List<BuiltInVoiceStage>();
        var result = await service.ProcessAudioAsync(CreateSpeechSamples(8000), config, stages.Add);

        Assert.True(result.Success);
        Assert.True(result.WasPolished);
        Assert.Equal(8000, localWhisper.ReceivedSampleCount);
        Assert.Equal("打开 Obsidian 记录今天的会议。", result.FinalText);
        Assert.Equal([BuiltInVoiceStage.Transcribing, BuiltInVoiceStage.Polishing], stages);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BuiltInVoiceImeService_FallsBackToRawTranscript_WhenMiniMaxPolishFails()
    {
        var localWhisper = new StubLocalWhisperTranscriber("呃，断网时润色失败自动兜底输出。");
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("""{"error":{"message":"network offline"}}""", Encoding.UTF8, "application/json")
        });

        using var httpClient = new HttpClient(handler);
        using var service = new BuiltInVoiceImeService(httpClient, localWhisper: localWhisper);
        var config = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider.BuiltInLocalWhisper,
            LlmPolishEnabled = true,
            LlmEndpoint = BuiltInVoiceImeConfig.MiniMaxLlmEndpoint,
            LlmModel = BuiltInVoiceImeConfig.MiniMaxLlmModel,
            LlmApiKey = "sk-cp-test"
        };

        var result = await service.ProcessAudioAsync(CreateSpeechSamples(8000), config);

        Assert.True(result.Success);
        Assert.False(result.WasPolished);
        Assert.Equal("断网时润色失败自动兜底输出。", result.FinalText);
        Assert.False(string.IsNullOrWhiteSpace(result.WarningMessage));
    }

    [Fact]
    public async Task MainViewModel_BuiltInLlmVoice_BypassesVbCableAndInsertsTranscribedText()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rb-builtin-ime-{Guid.NewGuid():N}.json");
        try
        {
            var config = new ConfigService(path);
            var bt = new FakeBluetoothManager();
            var inserter = new RecordingPhraseInserter();
            var stubVoice = new StubBuiltInVoiceService(new BuiltInVoiceResult(true, "Chromecast 纯离线识别成功。", "Chromecast 纯离线识别成功。", false));

            using var vm = new MainViewModel(config, bt);
            vm.CommonPhraseInserterForTest = inserter;
            vm.BuiltInVoiceImeServiceForTest = stubVoice;

            vm.IntegrationsVm.ApplyQwen3AsrOfflinePresetCommand.Execute(null);
            vm.IntegrationsVm.BuiltInAutoStartCapsWriterServer = false;
            vm.IntegrationsVm.ActivateBuiltInLlmVoiceCommand.Execute(null);

            Assert.Equal(TargetInputTool.BuiltInLlmVoice, config.Current.InputTool.Tool);
            Assert.Equal(BuiltInAsrProvider.CapsWriterWebSocket, config.Current.BuiltInVoiceIme.AsrProvider);
            Assert.Equal(BuiltInVoiceImeConfig.DefaultCapsWriterModel, config.Current.BuiltInVoiceIme.AsrModel);
            Assert.True(bt.BypassVirtualAudioOutput);

            short[] sampleChunk = new short[8000];
            bt.EmitSession(sampleChunk);
            await vm.PendingBuiltInVoiceTaskForTest;

            Assert.Equal(8000, stubVoice.ReceivedSampleCount);
            Assert.Single(inserter.InsertedTexts);
            Assert.Equal("Chromecast 纯离线识别成功。", inserter.InsertedTexts[0]);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void ConfigureCapsWriterWebSocket_DisablesProxyForLoopbackAndAddsBinarySubProtocol()
    {
        using var localWs = new ClientWebSocket();
        BuiltInVoiceImeService.ConfigureCapsWriterWebSocket(localWs, new Uri("ws://127.0.0.1:6016"));
        Assert.Null(localWs.Options.Proxy);
        Assert.Throws<ArgumentException>(() => localWs.Options.AddSubProtocol("binary"));

        using var remoteWs = new ClientWebSocket();
        BuiltInVoiceImeService.ConfigureCapsWriterWebSocket(remoteWs, new Uri("wss://asr.example.com/ws"));
        Assert.Throws<ArgumentException>(() => remoteWs.Options.AddSubProtocol("binary"));
    }

    [Fact]
    public void VoiceWaveformHelpers_ComputeLevelAndBuildEngineTitle()
    {
        Assert.Equal(0f, MainViewModel.ComputeNormalizedVoiceLevel([]));
        Assert.Equal(0f, MainViewModel.ComputeNormalizedVoiceLevel(new short[320]));

        short[] speech = new short[320];
        for (int i = 0; i < speech.Length; i++)
        {
            speech[i] = (short)(Math.Sin(i * 0.2) * 3200);
        }
        float level = MainViewModel.ComputeNormalizedVoiceLevel(speech);
        Assert.InRange(level, 0.2f, 1.0f);

        var qwenCfg = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider.CapsWriterWebSocket,
            AsrModel = "Qwen3-ASR-1.7B",
            LlmPolishEnabled = true,
            LlmEndpoint = BuiltInVoiceImeConfig.DeepSeekLlmEndpoint
        };
        string title = MainViewModel.BuildBuiltInVoiceFeedbackTitle(qwenCfg);
        Assert.Contains("Qwen3-ASR-1.7B", title);
        Assert.Contains("DeepSeek", title);

        var center = new ActionFeedbackCenter();
        var presented = center.RecordStatus(
            "builtin_voice_ime",
            title,
            "Listening...",
            ActionFeedbackVisualMode.VoiceListening,
            TimeSpan.FromMinutes(5));
        Assert.NotNull(presented);
        Assert.Equal(ActionFeedbackVisualMode.VoiceListening, presented!.VisualMode);
        Assert.Equal(TimeSpan.FromMinutes(5), presented.Duration);
        center.UpdateVoiceLevel(level);
        Assert.Equal(level, center.CurrentVoiceLevel);
    }

    [Fact]
    public async Task BuiltInVoiceImeService_IgnoresSilenceAndSuppressesHotwordHallucination()
    {
        var whisper = new StubLocalWhisperTranscriber(BuiltInVoiceImeConfig.DefaultHotwords + BuiltInVoiceImeConfig.DefaultHotwords);
        using var service = new BuiltInVoiceImeService(localWhisper: whisper);
        var config = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider.BuiltInLocalWhisper
        };

        // 1. Pure silence is dropped before reaching ASR.
        var silentResult = await service.ProcessAudioAsync(new short[16000], config);
        Assert.False(silentResult.Success);
        Assert.Equal(0, whisper.ReceivedSampleCount);
        Assert.Contains("未检测到说话声音", silentResult.ErrorMessage);

        // 2. If ASR echoes the hotwords list anyway, hallucination filter suppresses it.
        var hallucinated = await service.ProcessAudioAsync(CreateSpeechSamples(16000), config);
        Assert.False(hallucinated.Success);
        Assert.Equal(16000, whisper.ReceivedSampleCount);
        Assert.True(BuiltInVoiceImeService.IsLikelyHotwordHallucination(
            BuiltInVoiceImeConfig.DefaultHotwords + BuiltInVoiceImeConfig.DefaultHotwords,
            BuiltInVoiceImeConfig.DefaultHotwords));

        // 3. Real sentence containing multiple hotwords is NOT suppressed.
        Assert.False(BuiltInVoiceImeService.IsLikelyHotwordHallucination(
            "打开 Obsidian 和 Antigravity 测试一下 Chromecast 蓝牙遥控器。",
            BuiltInVoiceImeConfig.DefaultHotwords));

        // 4. OpenAI HTTP mode with ws:// endpoint returns clear guidance instead of HTTP 426.
        var mismatchCfg = new BuiltInVoiceImeConfig
        {
            AsrProvider = BuiltInAsrProvider.OpenAiCompatible,
            AsrEndpoint = BuiltInVoiceImeConfig.LocalCapsWriterEndpoint
        };
        var conn = await service.TestConnectionAsync(mismatchCfg);
        Assert.False(conn.AsrOk);
        Assert.Contains("本机千问 Qwen3-ASR", conn.AsrMessage);
    }

    private sealed class FailingPhraseInserter : ICommonPhraseInserter
    {
        public int Attempts { get; private set; }
        public CommonPhraseTarget? CaptureTarget() => null;
        public bool IsTargetActive(CommonPhraseTarget target) => true;
        public bool InsertText(string text, CommonPhraseTarget? expectedTarget = null)
        {
            Attempts++;
            return false;
        }
        public void RestorePendingClipboard() { }
    }

    [Fact]
    public async Task MainViewModel_BuiltInLlmVoice_FallsBackToUnicodeSendInput_WhenClipboardPasteFails()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rb-builtin-ime-fallback-{Guid.NewGuid():N}.json");
        try
        {
            var config = new ConfigService(path);
            var bt = new FakeBluetoothManager();
            var failingClipboard = new FailingPhraseInserter();
            var fallbackTexts = new List<string>();
            var stubVoice = new StubBuiltInVoiceService(new BuiltInVoiceResult(true, "剪贴板有截图也能正常上屏。", "剪贴板有截图也能正常上屏。", false));

            using var vm = new MainViewModel(config, bt);
            vm.CommonPhraseInserterForTest = failingClipboard;
            vm.BuiltInVoiceImeServiceForTest = stubVoice;
            vm.SendUnicodeTextFallbackForTest = text =>
            {
                fallbackTexts.Add(text);
                return true;
            };

            vm.IntegrationsVm.ApplyQwen3AsrOfflinePresetCommand.Execute(null);
            vm.IntegrationsVm.BuiltInAutoStartCapsWriterServer = false;
            vm.IntegrationsVm.ActivateBuiltInLlmVoiceCommand.Execute(null);

            bt.EmitSession(CreateSpeechSamples(8000));
            await vm.PendingBuiltInVoiceTaskForTest;

            Assert.Equal(1, failingClipboard.Attempts);
            Assert.Single(fallbackTexts);
            Assert.Equal("剪贴板有截图也能正常上屏。", fallbackTexts[0]);
            Assert.Null(vm.ActionFeedbackCenter.CurrentPresentation);

            // When both clipboard paste and Unicode fallback fail, surface failure toast.
            vm.SendUnicodeTextFallbackForTest = _ => false;
            bt.EmitSession(CreateSpeechSamples(8000));
            await vm.PendingBuiltInVoiceTaskForTest;

            Assert.Equal(2, failingClipboard.Attempts);
            Assert.NotNull(vm.ActionFeedbackCenter.CurrentPresentation);
            Assert.Equal(ActionFeedbackKind.Failure, vm.ActionFeedbackCenter.CurrentPresentation!.Kind);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
    }
}

// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Core.VoiceIme;

public enum BuiltInVoiceStage
{
    Transcribing,
    Polishing
}

public sealed record BuiltInVoiceResult(
    bool Success,
    string FinalText,
    string RawTranscript,
    bool WasPolished,
    string? WarningMessage = null,
    string? ErrorMessage = null);

public sealed record BuiltInVoiceConnectionTestResult(
    bool AsrOk,
    string AsrMessage,
    bool LlmOk,
    string LlmMessage);

public interface IBuiltInVoiceImeService : IDisposable
{
    Task<BuiltInVoiceResult> ProcessAudioAsync(
        short[] pcm16Samples,
        BuiltInVoiceImeConfig config,
        Action<BuiltInVoiceStage>? onStageChanged = null,
        CancellationToken cancellationToken = default);

    Task<BuiltInVoiceConnectionTestResult> TestConnectionAsync(
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Local-first voice IME pipeline:
///   1. ASR: In-process offline Whisper.net (default, works 100% offline) OR local CapsWriter WebSocket OR OpenAI-compatible HTTP
///   2. Post-process: local filler-word regex + optional LLM polish (Ollama / DeepSeek / MiniMax)
/// </summary>
public sealed class BuiltInVoiceImeService : IBuiltInVoiceImeService
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<ClientWebSocket> _webSocketFactory;
    private readonly ILocalWhisperTranscriber? _localWhisper;
    private readonly bool _ownsLocalWhisper;

    public BuiltInVoiceImeService(
        HttpClient? httpClient = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        ILocalWhisperTranscriber? localWhisper = null,
        bool ownsLocalWhisper = false)
    {
        _ownsHttpClient = httpClient == null;
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _webSocketFactory = webSocketFactory ?? (() => new ClientWebSocket());
        _localWhisper = localWhisper;
        _ownsLocalWhisper = ownsLocalWhisper;
    }

    public async Task<BuiltInVoiceResult> ProcessAudioAsync(
        short[] pcm16Samples,
        BuiltInVoiceImeConfig config,
        Action<BuiltInVoiceStage>? onStageChanged = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var effective = config.Clone();
        effective.Normalize();

        if (pcm16Samples.Length < BuiltInVoiceAudioBuffer.MinSamplesToTranscribe)
        {
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: "录音时间过短，已忽略。");
        }

        if (!HasAudibleSpeech(pcm16Samples))
        {
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: "未检测到说话声音，已忽略。");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(effective.RequestTimeoutSeconds));

        onStageChanged?.Invoke(BuiltInVoiceStage.Transcribing);
        string rawText;
        try
        {
            rawText = effective.AsrProvider switch
            {
                BuiltInAsrProvider.BuiltInLocalWhisper => await TranscribeViaLocalWhisperAsync(pcm16Samples, effective, timeoutCts.Token).ConfigureAwait(false),
                BuiltInAsrProvider.CapsWriterWebSocket => await TranscribeViaCapsWriterAsync(pcm16Samples, effective, timeoutCts.Token).ConfigureAwait(false),
                _ => await TranscribeViaOpenAiCompatibleAsync(pcm16Samples, effective, timeoutCts.Token).ConfigureAwait(false)
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: "语音识别超时，请检查本地模型或服务状态。");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Built-in ASR failed: {ex.Message}", nameof(BuiltInVoiceImeService));
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: ex.Message);
        }

        rawText = rawText.Trim();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: "未识别到有效语音内容。");
        }

        if (IsLikelyHotwordHallucination(rawText, effective.Hotwords))
        {
            AppLogger.Warn($"Suppressed suspected ASR hotword hallucination output (len={rawText.Length}).", nameof(BuiltInVoiceImeService));
            return new BuiltInVoiceResult(false, string.Empty, string.Empty, false, ErrorMessage: "未检测到说话声音，已忽略。");
        }

        string processed = effective.FilterFillerWordsLocally
            ? FillerWordFilter.Clean(rawText)
            : rawText;

        if (!effective.LlmPolishEnabled || processed.Length < effective.MinPolishLength)
        {
            return new BuiltInVoiceResult(true, processed, rawText, WasPolished: false);
        }

        onStageChanged?.Invoke(BuiltInVoiceStage.Polishing);
        try
        {
            using var polishCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            polishCts.CancelAfter(TimeSpan.FromSeconds(Math.Min(effective.RequestTimeoutSeconds, 12)));
            string polished = await PolishViaLlmAsync(processed, effective, polishCts.Token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(polished))
            {
                return new BuiltInVoiceResult(true, polished.Trim(), rawText, WasPolished: true);
            }
            return new BuiltInVoiceResult(true, processed, rawText, WasPolished: false, WarningMessage: "大模型返回为空，已使用识别原文。");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Built-in LLM polish failed, falling back to raw ASR transcript: {ex.Message}", nameof(BuiltInVoiceImeService));
            return new BuiltInVoiceResult(true, processed, rawText, WasPolished: false, WarningMessage: $"润色失败已回退原文：{ex.Message}");
        }
    }

    public async Task<BuiltInVoiceConnectionTestResult> TestConnectionAsync(
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken = default)
    {
        var effective = config.Clone();
        effective.Normalize();

        bool asrOk;
        string asrMsg;
        if (effective.AsrProvider == BuiltInAsrProvider.BuiltInLocalWhisper)
        {
            string resolvedPath = LocalWhisperModelManager.ResolveModelPath(effective.LocalModelPath, effective.LocalModelId);
            if (_localWhisper == null)
            {
                asrOk = File.Exists(resolvedPath);
                asrMsg = asrOk ? $"已找到本地模型：{resolvedPath}" : $"未找到本地模型：{resolvedPath}";
            }
            else
            {
                (asrOk, asrMsg) = await _localWhisper.VerifyModelAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (effective.AsrProvider == BuiltInAsrProvider.CapsWriterWebSocket)
        {
            (asrOk, asrMsg) = await TestCapsWriterConnectionAsync(effective.AsrEndpoint, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(effective.AsrApiKey) && !IsLoopbackOrLan(effective.AsrEndpoint))
            {
                asrOk = false;
                asrMsg = "请先填写 ASR API Key。";
            }
            else
            {
                (asrOk, asrMsg) = await TestOpenAiEndpointReachabilityAsync(effective.AsrEndpoint, effective.AsrApiKey, cancellationToken).ConfigureAwait(false);
            }
        }

        if (!effective.LlmPolishEnabled)
        {
            return new BuiltInVoiceConnectionTestResult(asrOk, asrMsg, true, "未启用 LLM 润色（纯本地快速直出）");
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            string reply = await PolishViaLlmAsync("嗯，那个，测试一下语音输入法润色。", effective, cts.Token).ConfigureAwait(false);
            bool llmOk = !string.IsNullOrWhiteSpace(reply);
            string llmMsg = llmOk ? $"连接成功（示例输出：{Truncate(reply, 24)}）" : "服务响应为空。";
            return new BuiltInVoiceConnectionTestResult(asrOk, asrMsg, llmOk, llmMsg);
        }
        catch (Exception ex)
        {
            return new BuiltInVoiceConnectionTestResult(asrOk, asrMsg, false, $"LLM 连接失败：{ex.Message}");
        }
    }

    private async Task<string> TranscribeViaLocalWhisperAsync(
        short[] pcm16Samples,
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken)
    {
        if (_localWhisper == null)
        {
            throw new InvalidOperationException("本地 Whisper 推理引擎未初始化。");
        }

        string modelPath = LocalWhisperModelManager.ResolveModelPath(config.LocalModelPath, config.LocalModelId);
        return await _localWhisper.TranscribeAsync(
            pcm16Samples,
            modelPath,
            config.AsrLanguage,
            config.Hotwords,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> TranscribeViaOpenAiCompatibleAsync(
        short[] pcm16Samples,
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(config.AsrEndpoint, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"无效的 ASR 接口地址：{config.AsrEndpoint}");
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"当前选择了 OpenAI HTTP 模式，但地址为 {uri.Scheme}://。如需连本机千问服务，请把「语音识别引擎」切回「本机千问 Qwen3-ASR」或点顶部预设按钮。");
        }

        if (string.IsNullOrWhiteSpace(config.AsrApiKey) && !IsLoopbackOrLan(config.AsrEndpoint))
        {
            throw new InvalidOperationException("云端 ASR 需要先在配置页填写 API Key。");
        }

        byte[] wavBytes = WavEncoder.EncodePcm16ToWav(pcm16Samples, WavEncoder.DefaultSampleRate);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(wavBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(fileContent, "file", "voice.wav");
        form.Add(new StringContent(config.AsrModel), "model");
        form.Add(new StringContent("json"), "response_format");

        if (!string.IsNullOrWhiteSpace(config.AsrLanguage) &&
            !string.Equals(config.AsrLanguage, "auto", StringComparison.OrdinalIgnoreCase))
        {
            form.Add(new StringContent(config.AsrLanguage), "language");
        }

        if (!string.IsNullOrWhiteSpace(config.Hotwords))
        {
            form.Add(new StringContent(config.Hotwords.Trim()), "prompt");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = form };
        if (!string.IsNullOrWhiteSpace(config.AsrApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.AsrApiKey);
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"ASR HTTP {(int)response.StatusCode}: {ExtractApiError(body)}");
        }

        return ParseTranscriptionResponse(body);
    }

    private async Task<string> TranscribeViaCapsWriterAsync(
        short[] pcm16Samples,
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(config.AsrEndpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "ws" && uri.Scheme != "wss"))
        {
            throw new InvalidOperationException($"无效的 CapsWriter WebSocket 地址：{config.AsrEndpoint}");
        }

        using var ws = _webSocketFactory();
        ConfigureCapsWriterWebSocket(ws, uri);
        await ws.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);

        string taskId = Guid.NewGuid().ToString("N");
        double timeStart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        byte[] floatBytes = WavEncoder.EncodePcm16ToFloat32Bytes(pcm16Samples);

        const int chunkBytes = 64000;
        int offset = 0;
        while (offset < floatBytes.Length)
        {
            int count = Math.Min(chunkBytes, floatBytes.Length - offset);
            bool isLastDataChunk = offset + count >= floatBytes.Length;
            string payloadJson = BuildCapsWriterAudioMessage(
                taskId,
                Convert.ToBase64String(floatBytes, offset, count),
                isFinal: isLastDataChunk,
                timeStart,
                config.AsrLanguage,
                config.Hotwords);

            await SendWebSocketTextAsync(ws, payloadJson, cancellationToken).ConfigureAwait(false);
            offset += count;
        }

        string? latestText = null;
        var receiveBuffer = new byte[16384];
        using var messageStream = new MemoryStream();

        while (ws.State == WebSocketState.Open)
        {
            messageStream.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return latestText ?? string.Empty;
                }
                messageStream.Write(receiveBuffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text) continue;

            string json = Encoding.UTF8.GetString(messageStream.GetBuffer(), 0, (int)messageStream.Length);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("task_id", out var respTaskId) &&
                !string.Equals(respTaskId.GetString(), taskId, StringComparison.Ordinal))
            {
                continue;
            }

            if (root.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                latestText = textProp.GetString();
            }

            if (root.TryGetProperty("is_final", out var finalProp) && finalProp.ValueKind == JsonValueKind.True)
            {
                break;
            }
        }

        if (ws.State == WebSocketState.Open)
        {
            try
            {
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignore graceful close errors after obtaining final result.
            }
        }

        return latestText ?? string.Empty;
    }

    private async Task<string> PolishViaLlmAsync(
        string transcript,
        BuiltInVoiceImeConfig config,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(config.LlmEndpoint, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"无效的 LLM 接口地址：{config.LlmEndpoint}");
        }

        string systemPrompt = config.LlmSystemPrompt;
        if (!string.IsNullOrWhiteSpace(config.Hotwords))
        {
            systemPrompt += "\n常用专有名词参考（请优先保留正确拼写）：" + config.Hotwords.Trim();
        }

        var payload = new
        {
            model = config.LlmModel,
            temperature = 0.1,
            stream = false,
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = transcript }
            }
        };

        string requestJson = JsonSerializer.Serialize(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(config.LlmApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.LlmApiKey);
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"LLM HTTP {(int)response.StatusCode}: {ExtractApiError(body)}");
        }

        return ParseChatCompletionResponse(body);
    }

    private async Task<(bool Ok, string Message)> TestCapsWriterConnectionAsync(string endpoint, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || (uri.Scheme != "ws" && uri.Scheme != "wss"))
        {
            return (false, $"无效的 WebSocket 地址：{endpoint}");
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var ws = _webSocketFactory();
            ConfigureCapsWriterWebSocket(ws, uri);
            await ws.ConnectAsync(uri, cts.Token).ConfigureAwait(false);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "ping", CancellationToken.None).ConfigureAwait(false);
            return (true, $"CapsWriter WebSocket 连接正常（{endpoint}）");
        }
        catch (Exception ex)
        {
            return (false, $"无法连接 CapsWriter 服务端：{ex.Message}");
        }
    }

    private async Task<(bool Ok, string Message)> TestOpenAiEndpointReachabilityAsync(
        string endpoint,
        string apiKey,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return (false, $"无效的 ASR 地址：{endpoint}");
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return (false,
                $"当前选择了 OpenAI HTTP 模式，但地址是 {uri.Scheme}://（WebSocket）。如需连本机千问服务，请将「语音识别引擎」切回「本机千问 Qwen3-ASR」或点击顶部预设按钮。");
        }

        string modelsUrl = endpoint.EndsWith("/audio/transcriptions", StringComparison.OrdinalIgnoreCase)
            ? endpoint[..^"/audio/transcriptions".Length] + "/models"
            : endpoint;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var request = new HttpRequestMessage(HttpMethod.Get, modelsUrl);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
            using var response = await _httpClient.SendAsync(request, cts.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return (true, "ASR API 鉴权与连通性正常。");
            }
            if ((int)response.StatusCode is 401 or 403)
            {
                return (false, "ASR API Key 无效或无权限（HTTP 401/403）。");
            }
            if ((int)response.StatusCode is 404 or 405)
            {
                return (true, $"ASR 服务地址可达（HTTP {(int)response.StatusCode}，不支持 GET 探测）。");
            }
            string err = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return (false, $"ASR 接口返回 HTTP {(int)response.StatusCode}：{ExtractApiError(err)}");
        }
        catch (Exception ex)
        {
            return (false, $"无法连接 ASR 接口：{ex.Message}");
        }
    }

    internal static bool HasAudibleSpeech(short[] pcm16Samples)
    {
        if (pcm16Samples == null || pcm16Samples.Length == 0) return false;

        // 50ms sliding windows at 16 kHz (800 samples) to distinguish real speech from silent press/release noise.
        const int windowSamples = 800;
        const int minPeakAmplitude = 320;
        const double minWindowRms = 0.006;

        int peakAbs = 0;
        double maxWindowRms = 0;
        int len = pcm16Samples.Length;

        for (int start = 0; start < len; start += windowSamples)
        {
            int end = Math.Min(start + windowSamples, len);
            double sumSquares = 0;
            for (int i = start; i < end; i++)
            {
                int v = pcm16Samples[i];
                int abs = v == short.MinValue ? 32768 : Math.Abs(v);
                if (abs > peakAbs) peakAbs = abs;
                double norm = v / 32768.0;
                sumSquares += norm * norm;
            }
            double rms = Math.Sqrt(sumSquares / (end - start));
            if (rms > maxWindowRms) maxWindowRms = rms;
        }

        return peakAbs >= minPeakAmplitude && maxWindowRms >= minWindowRms;
    }

    internal static bool IsLikelyHotwordHallucination(string transcript, string? hotwords)
    {
        if (string.IsNullOrWhiteSpace(transcript) || string.IsNullOrWhiteSpace(hotwords))
            return false;

        string[] terms = hotwords
            .Split([',', '，', '、', ';', '；', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(t => t.Length)
            .ToArray();

        if (terms.Length < 3) return false;

        string remaining = transcript;
        int matchedDistinctTerms = 0;
        foreach (string term in terms)
        {
            if (remaining.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                matchedDistinctTerms++;
                remaining = remaining.Replace(term, string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (matchedDistinctTerms < 3) return false;

        int leftoverMeaningfulChars = 0;
        foreach (char c in remaining)
        {
            if (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c)) continue;
            leftoverMeaningfulChars++;
        }

        return leftoverMeaningfulChars <= 2;
    }

    internal static void ConfigureCapsWriterWebSocket(ClientWebSocket ws, Uri uri)
    {
        // CapsWriter-Offline (Python websockets 16+) serves with subprotocols=["binary"]
        // and rejects handshakes without Sec-WebSocket-Protocol: binary with HTTP 400.
        ws.Options.AddSubProtocol("binary");
        if (IsLoopbackOrLan(uri.ToString()))
        {
            ws.Options.Proxy = null;
        }
    }

    internal static string BuildCapsWriterAudioMessage(
        string taskId,
        string base64Float32,
        bool isFinal,
        double timeStart,
        string language,
        string hotwords)
    {
        var msg = new
        {
            task_id = taskId,
            source = "mic",
            data = base64Float32,
            is_final = isFinal,
            time_start = timeStart,
            seg_duration = 15.0,
            seg_overlap = 2.0,
            context = hotwords?.Trim() ?? string.Empty,
            language = string.IsNullOrWhiteSpace(language) ? "auto" : language.Trim()
        };
        return JsonSerializer.Serialize(msg);
    }

    internal static string ParseTranscriptionResponse(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("text", out var textProp) &&
                textProp.ValueKind == JsonValueKind.String)
            {
                return textProp.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            return body.Trim();
        }
        return string.Empty;
    }

    internal static string ParseChatCompletionResponse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return string.Empty;
        }

        var first = choices[0];
        if (!first.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        string text = content.GetString() ?? string.Empty;
        int thinkEnd = text.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (thinkEnd >= 0 && text.Contains("<think>", StringComparison.OrdinalIgnoreCase))
        {
            text = text[(thinkEnd + "</think>".Length)..];
        }
        return text.Trim();
    }

    private static async Task SendWebSocketTextAsync(ClientWebSocket ws, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    private static bool IsLoopbackOrLan(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return false;
        if (uri.IsLoopback) return true;
        string host = uri.Host;
        return host.StartsWith("192.168.", StringComparison.Ordinal) ||
               host.StartsWith("10.", StringComparison.Ordinal) ||
               host.StartsWith("172.", StringComparison.Ordinal);
    }

    private static string ExtractApiError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "空响应";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String) return Truncate(err.GetString() ?? body, 120);
                if (err.ValueKind == JsonValueKind.Object &&
                    err.TryGetProperty("message", out var msg) &&
                    msg.ValueKind == JsonValueKind.String)
                {
                    return Truncate(msg.GetString() ?? body, 120);
                }
            }
        }
        catch
        {
            // Fall through to raw truncated body.
        }
        return Truncate(body.Trim(), 120);
    }

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..maxLen] + "…";

    public void Dispose()
    {
        if (_ownsLocalWhisper) _localWhisper?.Dispose();
        if (_ownsHttpClient) _httpClient.Dispose();
    }
}

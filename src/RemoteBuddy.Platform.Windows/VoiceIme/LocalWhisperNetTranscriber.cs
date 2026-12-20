// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text;
using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.VoiceIme;
using Whisper.net;

namespace RemoteBuddy.Platform.Windows.VoiceIme;

/// <summary>
/// In-process offline Whisper.cpp (Whisper.net) speech recognition engine.
/// Automatically prefers Vulkan GPU runtime when available and falls back cleanly to CPU.
/// </summary>
public sealed class LocalWhisperNetTranscriber : ILocalWhisperTranscriber
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WhisperFactory? _factory;
    private string? _loadedModelPath;
    private bool _disposed;

    public async Task<string> TranscribeAsync(
        short[] pcm16Samples,
        string modelPath,
        string language,
        string prompt,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            throw new FileNotFoundException(
                $"未找到本地离线语音模型文件：{modelPath}。请点击「一键下载模型」或将 ggml-*.bin 放入程序 models 目录。",
                modelPath);
        }

        float[] floatSamples = ConvertPcm16ToFloat(pcm16Samples);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var factory = EnsureFactoryLoadedLocked(modelPath);

            var builder = factory.CreateBuilder();
            string lang = string.IsNullOrWhiteSpace(language) ? "zh" : language.Trim();
            builder = builder.WithLanguage(lang);

            int threads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
            builder = builder.WithThreads(threads);

            string effectivePrompt = BuildChineseSafePrompt(lang, prompt);
            if (!string.IsNullOrWhiteSpace(effectivePrompt))
            {
                builder = builder.WithPrompt(effectivePrompt);
            }

            using var processor = builder.Build();
            var sb = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(floatSamples, cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(segment.Text))
                {
                    sb.Append(segment.Text);
                }
            }

            return sb.ToString().Trim();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(bool Ok, string Message)> VerifyModelAsync(
        string modelPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            return (false, $"未找到本地模型：{modelPath}（可点击下方「一键下载模型」直接拉取）。");
        }

        var fileInfo = new FileInfo(modelPath);
        if (fileInfo.Length < 10L * 1024 * 1024)
        {
            return (false, $"模型文件异常偏小（{fileInfo.Length / (1024.0 * 1024.0):F1} MB），可能未下载完整，请重新下载。");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureFactoryLoadedLocked(modelPath);
            double mb = fileInfo.Length / (1024.0 * 1024.0);
            return (true, $"本地离线语音大模型已就绪：{Path.GetFileName(modelPath)}（{mb:F0} MB，纯离线可用）");
        }
        catch (Exception ex)
        {
            return (false, $"本地模型加载失败：{ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private WhisperFactory EnsureFactoryLoadedLocked(string modelPath)
    {
        if (_factory != null && string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
        {
            return _factory;
        }

        _factory?.Dispose();
        _factory = null;
        _loadedModelPath = null;

        AppLogger.Info($"Loading local Whisper GGML model: {modelPath}", nameof(LocalWhisperNetTranscriber));
        _factory = WhisperFactory.FromPath(modelPath);
        _loadedModelPath = modelPath;
        return _factory;
    }

    private static float[] ConvertPcm16ToFloat(short[] samples)
    {
        float[] floats = new float[samples.Length];
        const float scale = 1.0f / 32768.0f;
        for (int i = 0; i < samples.Length; i++)
        {
            floats[i] = samples[i] * scale;
        }
        return floats;
    }

    private static string BuildChineseSafePrompt(string language, string hotwords)
    {
        bool isChinese = language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase);
        string cleanHotwords = (hotwords ?? string.Empty).Trim();

        if (!isChinese)
        {
            return cleanHotwords;
        }

        return string.IsNullOrEmpty(cleanHotwords)
            ? "以下是普通话简体中文语音转写，请输出简体中文与准确标点。"
            : $"以下是普通话简体中文语音转写，请输出简体中文与准确标点。常用专有名词：{cleanHotwords}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _gate.Wait();
        try
        {
            _factory?.Dispose();
            _factory = null;
            _loadedModelPath = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}

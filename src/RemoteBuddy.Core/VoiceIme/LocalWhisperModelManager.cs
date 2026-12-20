// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Core.VoiceIme;

public sealed record LocalWhisperModelOption(
    string Id,
    string FileName,
    string DisplayName,
    string ApproxSizeLabel,
    long MinExpectedBytes);

/// <summary>
/// Manages local offline GGML Whisper model discovery and one-click mirror download.
/// </summary>
public static class LocalWhisperModelManager
{
    public const string DefaultModelId = "small-q5_1";

    public static IReadOnlyList<LocalWhisperModelOption> Catalog { get; } =
    [
        new(
            Id: "small-q5_1",
            FileName: "ggml-small-q5_1.bin",
            DisplayName: "Whisper Small Q5_1（~190 MB · 推荐，无独显流畅）",
            ApproxSizeLabel: "~190 MB",
            MinExpectedBytes: 150L * 1024 * 1024),
        new(
            Id: "medium-q5_0",
            FileName: "ggml-medium-q5_0.bin",
            DisplayName: "Whisper Medium Q5_0（~539 MB · 更高中文准确率）",
            ApproxSizeLabel: "~539 MB",
            MinExpectedBytes: 450L * 1024 * 1024),
        new(
            Id: "large-v3-turbo-q5_0",
            FileName: "ggml-large-v3-turbo-q5_0.bin",
            DisplayName: "Whisper Large-v3-Turbo Q5_0（~574 MB · 最新大参数极速版）",
            ApproxSizeLabel: "~574 MB",
            MinExpectedBytes: 480L * 1024 * 1024)
    ];

    public static LocalWhisperModelOption GetOption(string? modelId) =>
        Catalog.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase)) ?? Catalog[0];

    public static string GetPortableModelsDirectory() =>
        Path.Combine(AppContext.BaseDirectory, "models");

    public static string GetUserModelsDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "RemoteBuddy", "models");
    }

    public static string GetDefaultDownloadPath(string? modelId)
    {
        var option = GetOption(modelId);
        // Prefer portable ./models folder next to the exe when writable so the whole folder stays portable.
        string portableDir = GetPortableModelsDirectory();
        if (TryEnsureWritableDirectory(portableDir))
        {
            return Path.Combine(portableDir, option.FileName);
        }

        string userDir = GetUserModelsDirectory();
        Directory.CreateDirectory(userDir);
        return Path.Combine(userDir, option.FileName);
    }

    /// <summary>
    /// Resolves an existing model file path: explicit config path first, then portable ./models, then %AppData%/RemoteBuddy/models.
    /// </summary>
    public static string ResolveModelPath(string? configuredPath, string? preferredModelId)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string expanded = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
            if (File.Exists(expanded)) return expanded;
        }

        var option = GetOption(preferredModelId);
        string[] candidateDirs = [GetPortableModelsDirectory(), GetUserModelsDirectory()];

        // 1. Exact match for selected preset
        foreach (string dir in candidateDirs)
        {
            string candidate = Path.Combine(dir, option.FileName);
            if (File.Exists(candidate)) return candidate;
        }

        // 2. Any .bin model manually dropped into ./models or %AppData%/RemoteBuddy/models
        foreach (string dir in candidateDirs)
        {
            if (!Directory.Exists(dir)) continue;
            string? anyModel = Directory.EnumerateFiles(dir, "ggml-*.bin", SearchOption.TopDirectoryOnly)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(anyModel)) return anyModel;
        }

        return !string.IsNullOrWhiteSpace(configuredPath)
            ? Environment.ExpandEnvironmentVariables(configuredPath.Trim())
            : Path.Combine(GetPortableModelsDirectory(), option.FileName);
    }

    public static IReadOnlyList<string> GetDownloadUrls(string fileName) =>
    [
        $"https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/{fileName}",
        $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{fileName}"
    ];

    public static async Task<string> DownloadModelAsync(
        string? modelId,
        string? targetPathOverride = null,
        IProgress<(double Percent, string Status)>? progress = null,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var option = GetOption(modelId);
        string targetPath = string.IsNullOrWhiteSpace(targetPathOverride)
            ? GetDefaultDownloadPath(option.Id)
            : Environment.ExpandEnvironmentVariables(targetPathOverride.Trim());

        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tempPath = targetPath + ".part";
        bool ownsClient = httpClient == null;
        HttpClient client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };

        try
        {
            Exception? lastError = null;
            foreach (string url in GetDownloadUrls(option.FileName))
            {
                try
                {
                    progress?.Report((0, $"正在连接镜像下载 {option.FileName}…"));
                    AppLogger.Info($"Downloading local Whisper model from {url} -> {targetPath}", nameof(LocalWhisperModelManager));

                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.UserAgent.ParseAdd("ChromecastVoiceIME/1.0");
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    long? totalBytes = response.Content.Headers.ContentLength;
                    await using var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    {
                        byte[] buffer = new byte[81920];
                        long received = 0;
                        long lastReportedBytes = 0;
                        int read;
                        while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                            received += read;
                            if (received - lastReportedBytes >= 512 * 1024 || (totalBytes.HasValue && received == totalBytes.Value))
                            {
                                lastReportedBytes = received;
                                double mb = received / (1024.0 * 1024.0);
                                double pct = totalBytes.HasValue && totalBytes.Value > 0
                                    ? Math.Clamp(received * 100.0 / totalBytes.Value, 0, 100)
                                    : 0;
                                string totalStr = totalBytes.HasValue ? $" / {totalBytes.Value / (1024.0 * 1024.0):F0} MB" : "";
                                progress?.Report((pct, $"下载中 {mb:F1} MB{totalStr} ({pct:F0}%)"));
                            }
                        }
                    }

                    File.Move(tempPath, targetPath, overwrite: true);
                    progress?.Report((100, $"模型下载完成：{targetPath}"));
                    AppLogger.Info($"Local Whisper model ready at {targetPath}", nameof(LocalWhisperModelManager));
                    return targetPath;
                }
                catch (OperationCanceledException)
                {
                    TryDelete(tempPath);
                    throw;
                }
                catch (Exception ex)
                {
                    TryDelete(tempPath);
                    lastError = ex;
                    AppLogger.Warn($"Model download failed from {url}: {ex.Message}", nameof(LocalWhisperModelManager));
                }
            }

            throw new InvalidOperationException($"所有镜像源均下载失败：{lastError?.Message}", lastError);
        }
        finally
        {
            if (ownsClient) client.Dispose();
        }
    }

    private static bool TryEnsureWritableDirectory(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}

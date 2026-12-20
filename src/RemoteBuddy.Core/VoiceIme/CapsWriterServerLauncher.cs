// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Net.Sockets;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Core.VoiceIme;

/// <summary>
/// Manages silent background startup of the local Qwen3-ASR (CapsWriter-Offline) server executable
/// so users do not need a separate VBScript or CapsWriter Client process.
/// </summary>
public static class CapsWriterServerLauncher
{
    public static async Task<bool> IsEndpointListeningAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return false;
        int port = uri.Port > 0 ? uri.Port : (uri.Scheme == "wss" ? 443 : 80);

        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(500));
            await tcp.ConnectAsync(uri.Host, port, cts.Token).ConfigureAwait(false);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<(bool StartedOrRunning, string Message)> EnsureRunningAsync(
        BuiltInVoiceImeConfig config,
        int waitSeconds = 12,
        CancellationToken cancellationToken = default)
    {
        if (await IsEndpointListeningAsync(config.AsrEndpoint, cancellationToken).ConfigureAwait(false))
        {
            return (true, $"千问 Qwen3-ASR 服务已在运行（{config.AsrEndpoint}）。");
        }

        string? exePath = config.ResolveCapsWriterServerExePath();
        if (string.IsNullOrEmpty(exePath))
        {
            return (false, "未找到千问服务端程序（start_server.exe）。请在上方填写 CapsWriter-Offline\\start_server.exe 路径，或将服务端文件夹拷入本程序同级 qwen3-asr-server\\ 目录。");
        }

        try
        {
            string? workDir = Path.GetDirectoryName(exePath);
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = string.IsNullOrEmpty(workDir) ? AppContext.BaseDirectory : workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process.Start(startInfo);
            AppLogger.Info($"Silently launched local Qwen3-ASR server: {exePath}", nameof(CapsWriterServerLauncher));
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Failed to launch Qwen3-ASR server at {exePath}", ex, nameof(CapsWriterServerLauncher));
            return (false, $"启动千问服务端失败：{ex.Message}");
        }

        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(2, waitSeconds));
        while (DateTimeOffset.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            if (await IsEndpointListeningAsync(config.AsrEndpoint, cancellationToken).ConfigureAwait(false))
            {
                return (true, $"已静默启动千问 Qwen3-ASR 服务（{config.AsrEndpoint}），可直接说话！");
            }
        }

        return (true, "已拉起千问服务端进程（首次加载 1.7B 模型可能需要 10–20 秒），请稍候再点「测试连通性」。");
    }
}

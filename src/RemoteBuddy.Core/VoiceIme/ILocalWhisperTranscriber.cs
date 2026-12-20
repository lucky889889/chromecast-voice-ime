// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Core.VoiceIme;

/// <summary>
/// Abstraction for an in-process offline speech-to-text model (implemented via Whisper.net on Windows).
/// </summary>
public interface ILocalWhisperTranscriber : IDisposable
{
    Task<string> TranscribeAsync(
        short[] pcm16Samples,
        string modelPath,
        string language,
        string prompt,
        CancellationToken cancellationToken = default);

    Task<(bool Ok, string Message)> VerifyModelAsync(
        string modelPath,
        CancellationToken cancellationToken = default);
}

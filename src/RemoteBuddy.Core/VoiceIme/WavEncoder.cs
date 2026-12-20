// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;

namespace RemoteBuddy.Core.VoiceIme;

/// <summary>
/// Zero-dependency encoders for 16 kHz, 16-bit mono PCM buffers produced by the BLE ATVV decoder.
/// </summary>
public static class WavEncoder
{
    public const int DefaultSampleRate = 16000;
    public const short DefaultChannels = 1;
    public const short DefaultBitsPerSample = 16;

    /// <summary>
    /// Wraps 16-bit signed PCM samples into an in-memory standard RIFF/WAVE payload.
    /// </summary>
    public static byte[] EncodePcm16ToWav(ReadOnlySpan<short> samples, int sampleRate = DefaultSampleRate)
    {
        int dataBytes = checked(samples.Length * sizeof(short));
        byte[] wav = new byte[44 + dataBytes];
        Span<byte> header = wav.AsSpan(0, 44);

        // RIFF chunk descriptor
        header[0] = (byte)'R';
        header[1] = (byte)'I';
        header[2] = (byte)'F';
        header[3] = (byte)'F';
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(4, 4), 36 + dataBytes);
        header[8] = (byte)'W';
        header[9] = (byte)'A';
        header[10] = (byte)'V';
        header[11] = (byte)'E';

        // fmt sub-chunk
        header[12] = (byte)'f';
        header[13] = (byte)'m';
        header[14] = (byte)'t';
        header[15] = (byte)' ';
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(16, 4), 16); // PCM subchunk size
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(20, 2), 1);  // AudioFormat = PCM
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(22, 2), DefaultChannels);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(24, 4), sampleRate);
        int byteRate = sampleRate * DefaultChannels * (DefaultBitsPerSample / 8);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(28, 4), byteRate);
        short blockAlign = DefaultChannels * (DefaultBitsPerSample / 8);
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(header.Slice(34, 2), DefaultBitsPerSample);

        // data sub-chunk
        header[36] = (byte)'d';
        header[37] = (byte)'a';
        header[38] = (byte)'t';
        header[39] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(40, 4), dataBytes);

        Span<byte> payload = wav.AsSpan(44);
        for (int i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(payload.Slice(i * 2, 2), samples[i]);
        }

        return wav;
    }

    /// <summary>
    /// Converts 16-bit signed PCM samples into little-endian float32 [-1.0, 1.0] bytes
    /// matching CapsWriter-Offline's WebSocket audio format.
    /// </summary>
    public static byte[] EncodePcm16ToFloat32Bytes(ReadOnlySpan<short> samples)
    {
        byte[] bytes = new byte[checked(samples.Length * sizeof(float))];
        Span<byte> dest = bytes.AsSpan();
        const float scale = 1.0f / 32768.0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float normalized = samples[i] * scale;
            BinaryPrimitives.WriteSingleLittleEndian(dest.Slice(i * 4, 4), normalized);
        }
        return bytes;
    }
}

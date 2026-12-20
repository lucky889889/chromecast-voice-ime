// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Core.VoiceIme;

/// <summary>
/// Thread-safe in-memory 16 kHz mono PCM accumulator for a single voice dictation session.
/// </summary>
public sealed class BuiltInVoiceAudioBuffer
{
    public const int SampleRate = WavEncoder.DefaultSampleRate;
    public const int MinSamplesToTranscribe = SampleRate / 4; // 0.25s
    public const int MaxSamples = SampleRate * 60 * 5;        // 5 minutes cap (~9.6 MB)

    private readonly object _lock = new();
    private short[] _buffer = new short[SampleRate * 8];
    private int _count;
    private bool _active;

    public bool IsActive
    {
        get { lock (_lock) return _active; }
    }

    public double DurationSeconds
    {
        get { lock (_lock) return (double)_count / SampleRate; }
    }

    public void Begin()
    {
        lock (_lock)
        {
            _count = 0;
            _active = true;
        }
    }

    public void Append(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return;
        lock (_lock)
        {
            if (!_active) return;
            int remaining = MaxSamples - _count;
            if (remaining <= 0) return;

            int toCopy = Math.Min(samples.Length, remaining);
            int needed = _count + toCopy;
            if (_buffer.Length < needed)
            {
                int nextCapacity = Math.Min(MaxSamples, Math.Max(needed, _buffer.Length * 2));
                Array.Resize(ref _buffer, nextCapacity);
            }

            samples.Slice(0, toCopy).CopyTo(_buffer.AsSpan(_count, toCopy));
            _count += toCopy;
        }
    }

    public short[] CompleteAndTakeSamples()
    {
        lock (_lock)
        {
            _active = false;
            if (_count == 0) return [];
            var result = new short[_count];
            Array.Copy(_buffer, 0, result, 0, _count);
            _count = 0;
            return result;
        }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            _active = false;
            _count = 0;
        }
    }
}

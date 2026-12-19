using NAudio.CoreAudioApi;
using NAudio.Wave;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Windows;

/// <summary>
/// Captures 16 kHz mono float32 audio chunks in [-1, 1] via NAudio WaveInEvent,
/// resolving full friendly microphone names through WASAPI MMDeviceEnumerator.
/// </summary>
public sealed class AudioCaptureService : IAudioCaptureService
{
    public const int TargetSampleRate = 16_000;

    private readonly object _lock = new();
    private WaveInEvent? _waveIn;
    private float _gain = 1.0f;
    private bool _disposed;

    public bool IsCapturing { get; private set; }
    public event EventHandler<float[]>? AudioChunkAvailable;
    public event EventHandler<float>? InputLevelChanged;
    public event EventHandler<string>? CaptureError;

    public IReadOnlyList<AudioDeviceInfo> GetInputDevices()
    {
        var result = new List<AudioDeviceInfo>();
        var fullNames = TryGetFriendlyCaptureNames();

        for (var i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            var caps = WaveInEvent.GetCapabilities(i);
            var shortName = caps.ProductName?.Trim() ?? $"Microphone {i + 1}";
            var matchedFull = fullNames.FirstOrDefault(n =>
                n.StartsWith(shortName, StringComparison.OrdinalIgnoreCase)
                || shortName.StartsWith(n[..Math.Min(n.Length, 20)], StringComparison.OrdinalIgnoreCase));

            result.Add(new AudioDeviceInfo(
                Id: i.ToString(),
                Name: matchedFull ?? shortName,
                IsDefault: i == 0));
        }

        return result;
    }

    public void Start(string? deviceId, float gain = 1.0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lock)
        {
            StopUnsafe();

            if (WaveInEvent.DeviceCount == 0)
            {
                throw new InvalidOperationException("No microphone input devices were found.");
            }

            var deviceNumber = 0;
            if (!string.IsNullOrWhiteSpace(deviceId)
                && int.TryParse(deviceId, out var parsed)
                && parsed >= 0
                && parsed < WaveInEvent.DeviceCount)
            {
                deviceNumber = parsed;
            }

            _gain = Math.Clamp(gain, 0.2f, 4.0f);
            _waveIn = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(TargetSampleRate, 16, 1),
                BufferMilliseconds = 80,
                NumberOfBuffers = 4
            };

            _waveIn.DataAvailable += OnDataAvailable;
            _waveIn.RecordingStopped += OnRecordingStopped;
            _waveIn.StartRecording();
            IsCapturing = true;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopUnsafe();
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded < 2) return;

        var sampleCount = e.BytesRecorded / 2;
        var floats = new float[sampleCount];
        var gain = _gain;
        double sumSquares = 0.0;

        for (var i = 0; i < sampleCount; i++)
        {
            var pcm16 = BitConverter.ToInt16(e.Buffer, i * 2);
            var normalized = (pcm16 / 32768f) * gain;
            if (normalized > 1f) normalized = 1f;
            else if (normalized < -1f) normalized = -1f;

            floats[i] = normalized;
            sumSquares += normalized * normalized;
        }

        var rms = (float)Math.Sqrt(sumSquares / sampleCount);
        // Scale gently so typical speech sits clearly between 0.2 and 0.9 on the meter.
        var displayLevel = Math.Clamp(rms * 3.8f, 0f, 1f);

        InputLevelChanged?.Invoke(this, displayLevel);
        AudioChunkAvailable?.Invoke(this, floats);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        IsCapturing = false;
        if (e.Exception is not null)
        {
            CaptureError?.Invoke(this, e.Exception.Message);
        }
    }

    private void StopUnsafe()
    {
        if (_waveIn is null)
        {
            IsCapturing = false;
            return;
        }

        var old = _waveIn;
        _waveIn = null;
        IsCapturing = false;

        old.DataAvailable -= OnDataAvailable;
        old.RecordingStopped -= OnRecordingStopped;
        try { old.StopRecording(); } catch { }
        old.Dispose();
    }

    private static List<string> TryGetFriendlyCaptureNames()
    {
        var names = new List<string>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                if (!string.IsNullOrWhiteSpace(device.FriendlyName))
                {
                    names.Add(device.FriendlyName);
                }
            }
        }
        catch
        {
            // Fall back cleanly to WaveInEvent short product names
        }
        return names;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}

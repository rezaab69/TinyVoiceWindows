using System.Runtime.InteropServices;
using System.Text;
using TinyVoice.Core.Abstractions;

namespace TinyVoice.Engine.TinyAsr;

/// <summary>
/// Optional spoken language identifier backed by TinyLID inside tinyasr.dll.
/// </summary>
public sealed class TinyLidDetector : ILanguageDetector
{
    private readonly object _lock = new();
    private TinyLidModelHandle? _handle;
    private string[] _languages = [];
    private bool _hasVad;
    private bool _disposed;

    public bool IsLoaded
    {
        get { lock (_lock) { return _handle is { IsInvalid: false }; } }
    }

    public async Task LoadAsync(string modelPath, string? vadPath, int threads, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var modelBytes = await File.ReadAllBytesAsync(modelPath, cancellationToken).ConfigureAwait(false);
        byte[]? vadBytes = !string.IsNullOrWhiteSpace(vadPath) && File.Exists(vadPath)
            ? await File.ReadAllBytesAsync(vadPath, cancellationToken).ConfigureAwait(false)
            : null;

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = LoadNative(modelBytes, vadBytes, threads, out var hasVad, out var langs);

            lock (_lock)
            {
                var old = _handle;
                _handle = handle;
                _hasVad = hasVad;
                _languages = langs;
                old?.Dispose();
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Unload()
    {
        lock (_lock)
        {
            _handle?.Dispose();
            _handle = null;
            _languages = [];
            _hasVad = false;
        }
    }

    public unsafe string? DetectLanguage(ReadOnlySpan<float> pcm16kMono, IReadOnlyList<string> allowedLanguages)
    {
        if (pcm16kMono.Length < 4000 || allowedLanguages.Count == 0)
        {
            return null;
        }

        lock (_lock)
        {
            if (_handle is null || _handle.IsInvalid || _languages.Length == 0)
            {
                return null;
            }

            var rawHandle = _handle.DangerousGetHandle();
            ReadOnlySpan<float> input = pcm16kMono;
            float[]? speechBuf = null;

            if (_hasVad)
            {
                speechBuf = new float[pcm16kMono.Length];
                fixed (float* inPtr = pcm16kMono)
                fixed (float* outPtr = speechBuf)
                {
                    var written = TinyAsrNative.tinylid_speech(rawHandle, inPtr, (nuint)pcm16kMono.Length, outPtr);
                    if (written >= 4000)
                    {
                        input = speechBuf.AsSpan(0, (int)written);
                    }
                    else if (written == 0)
                    {
                        return null;
                    }
                }
            }

            var probs = new float[_languages.Length];
            fixed (float* inPtr = input)
            fixed (float* probPtr = probs)
            {
                var rc = TinyAsrNative.tinylid_predict_parallel(rawHandle, inPtr, (nuint)input.Length, 16_000, exact: 0, probPtr);
                if (rc != 0)
                {
                    return null;
                }
            }

            var restricted = new float[_languages.Length];
            var langsJoined = string.Join(',', allowedLanguages) + "\0";
            var langsBytes = Encoding.UTF8.GetBytes(langsJoined);
            fixed (float* probPtr = probs)
            fixed (float* outPtr = restricted)
            fixed (byte* langPtr = langsBytes)
            {
                TinyAsrNative.tinylid_restrict(rawHandle, probPtr, langPtr, outPtr);
            }

            var bestIdx = -1;
            var bestScore = 0.0f;
            for (var i = 0; i < _languages.Length; i++)
            {
                var code = _languages[i];
                if (code is "other" or "nospeech")
                {
                    continue;
                }

                if (restricted[i] > bestScore && allowedLanguages.Any(a => IsLanguageMatch(a, code)))
                {
                    bestScore = restricted[i];
                    bestIdx = i;
                }
            }

            if (bestIdx < 0 || bestScore < 0.25f)
            {
                return null;
            }

            var winner = _languages[bestIdx];
            return allowedLanguages.FirstOrDefault(a => IsLanguageMatch(a, winner));
        }
    }

    private static bool IsLanguageMatch(string allowed, string detected)
    {
        if (allowed.Equals(detected, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var allowedBase = allowed.Split('-', '_')[0];
        var detectedBase = detected.Split('-', '_')[0];
        return allowedBase.Equals(detectedBase, StringComparison.OrdinalIgnoreCase);
    }

    private static unsafe TinyLidModelHandle LoadNative(
        byte[] modelBytes,
        byte[]? vadBytes,
        int threads,
        out bool hasVad,
        out string[] languages)
    {
        fixed (byte* ptr = modelBytes)
        {
            var raw = TinyAsrNative.tinylid_load(ptr, (nuint)modelBytes.Length);
            if (raw == nint.Zero)
            {
                throw new InvalidDataException("Invalid TinyLID model file (tinylid.bin).");
            }

            TinyAsrNative.tinylid_set_threads(raw, (uint)Math.Max(1, threads));
            hasVad = false;
            if (vadBytes is { Length: > 0 })
            {
                fixed (byte* vadPtr = vadBytes)
                {
                    hasVad = TinyAsrNative.tinylid_set_vad(raw, vadPtr, (nuint)vadBytes.Length) == 0;
                }
            }

            var count = TinyAsrNative.tinylid_num_languages(raw);
            languages = new string[count];
            for (uint i = 0; i < count; i++)
            {
                var namePtr = TinyAsrNative.tinylid_language(raw, i);
                languages[i] = Marshal.PtrToStringUTF8(namePtr) ?? string.Empty;
            }

            return new TinyLidModelHandle(raw);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unload();
    }
}

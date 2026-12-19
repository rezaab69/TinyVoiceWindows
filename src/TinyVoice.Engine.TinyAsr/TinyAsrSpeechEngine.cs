using System.Runtime.InteropServices;
using System.Text;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Engine.TinyAsr;

/// <summary>
/// Production <see cref="ISpeechEngine"/> implementation backed by the native Rust TinyASR C API.
/// </summary>
public sealed class TinyAsrSpeechEngine : ISpeechEngine
{
    private readonly object _lock = new();
    private TinyAsrModelsHandle? _modelsHandle;
    private LoadedModelInfo? _loadedModel;
    private bool _disposed;

    public string EngineName => "TinyASR (INT4 Offline)";
    public uint ApiVersion { get; }
    public bool IsNativeLibraryAvailable { get; }
    public LoadedModelInfo? LoadedModel
    {
        get { lock (_lock) { return _loadedModel; } }
    }

    public TinyAsrSpeechEngine()
    {
        try
        {
            ApiVersion = TinyAsrNative.tinyasr_version();
            IsNativeLibraryAvailable = ApiVersion > 0;
        }
        catch (DllNotFoundException)
        {
            ApiVersion = 0;
            IsNativeLibraryAvailable = false;
        }
        catch (BadImageFormatException)
        {
            ApiVersion = 0;
            IsNativeLibraryAvailable = false;
        }
    }

    public async Task<LoadedModelInfo> LoadModelAsync(
        ModelCatalogEntry model,
        string modelFilePath,
        string vadFilePath,
        string? paragraphModelPath,
        int threads,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsNativeLibraryAvailable)
        {
            throw new DllNotFoundException("Native library tinyasr.dll is unavailable. Run native/build-native.ps1.");
        }

        // Read model files asynchronously off the UI thread.
        var asrBytes = await File.ReadAllBytesAsync(modelFilePath, cancellationToken).ConfigureAwait(false);
        var vadBytes = await File.ReadAllBytesAsync(vadFilePath, cancellationToken).ConfigureAwait(false);
        byte[]? paraBytes = !string.IsNullOrWhiteSpace(paragraphModelPath) && File.Exists(paragraphModelPath)
            ? await File.ReadAllBytesAsync(paragraphModelPath, cancellationToken).ConfigureAwait(false)
            : null;

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var newHandle = LoadNativeModels(asrBytes, vadBytes, out var err);
            if (newHandle.IsInvalid)
            {
                newHandle.Dispose();
                throw new InvalidDataException($"TinyASR failed to load {model.FileName}: {err}");
            }

            var hasPara = false;
            if (paraBytes is { Length: > 0 })
            {
                hasPara = SetParagraphModel(newHandle, paraBytes, out _);
            }

            TinyAsrNative.tinyasr_set_threads(newHandle.DangerousGetHandle(), (uint)Math.Max(1, threads));

            var langCount = TinyAsrNative.tinyasr_lang_count(newHandle.DangerousGetHandle());
            var languages = new List<string>((int)langCount);
            for (uint i = 0; i < langCount; i++)
            {
                var ptr = TinyAsrNative.tinyasr_lang(newHandle.DangerousGetHandle(), i);
                var code = Marshal.PtrToStringUTF8(ptr);
                if (!string.IsNullOrEmpty(code))
                {
                    languages.Add(code);
                }
            }

            var chunkMs = TinyAsrNative.tinyasr_chunk_ms(newHandle.DangerousGetHandle());
            var info = new LoadedModelInfo(
                model.Id,
                model.DisplayName,
                languages,
                chunkMs,
                hasPara,
                HasLanguageDetector: false,
                EngineApiVersion: ApiVersion);

            lock (_lock)
            {
                var old = _modelsHandle;
                _modelsHandle = newHandle;
                _loadedModel = info;
                // Safe even if an older session is finishing because TinyAsrSessionHandle holds a ref count.
                old?.Dispose();
            }

            return info;
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Unload()
    {
        lock (_lock)
        {
            _modelsHandle?.Dispose();
            _modelsHandle = null;
            _loadedModel = null;
        }
    }

    public ISpeechSession CreateSession(
        IReadOnlyList<string>? allowedLanguages,
        string? startLanguage,
        int beamWidth,
        bool lowCpu)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        TinyAsrModelsHandle models;
        lock (_lock)
        {
            models = _modelsHandle ?? throw new InvalidOperationException("No TinyASR model is currently loaded.");
            return CreateSessionUnsafe(models, allowedLanguages, startLanguage, beamWidth, lowCpu);
        }
    }

    public Task<IReadOnlyList<WordToken>> TranscribeAudioAsync(
        float[] pcm16kMono,
        IReadOnlyList<string>? allowedLanguages,
        int beamWidth,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        TinyAsrModelsHandle models;
        lock (_lock)
        {
            models = _modelsHandle ?? throw new InvalidOperationException("No TinyASR model is currently loaded.");
        }

        return Task.Run<IReadOnlyList<WordToken>>(() =>
        {
            using var fileHandle = CreateFileHandle(models, pcm16kMono, allowedLanguages, beamWidth);
            var words = new List<WordToken>();
            while (!cancellationToken.IsCancellationRequested)
            {
                var ptr = TinyAsrNative.tinyasr_file_next(fileHandle.DangerousGetHandle());
                if (ptr == nint.Zero)
                {
                    break;
                }

                var json = Marshal.PtrToStringUTF8(ptr);
                words.AddRange(TinyAsrEventParser.ParseWordArray(json));

                var prog = TinyAsrNative.tinyasr_file_progress(fileHandle.DangerousGetHandle());
                if (prog >= 0f)
                {
                    progress?.Report(prog);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(1.0);
            return words;
        }, cancellationToken);
    }

    private static unsafe TinyAsrModelsHandle LoadNativeModels(byte[] asrBytes, byte[] vadBytes, out string error)
    {
        Span<byte> errBuf = stackalloc byte[512];
        errBuf.Clear();

        fixed (byte* asrPtr = asrBytes)
        fixed (byte* vadPtr = vadBytes)
        fixed (byte* errPtr = errBuf)
        {
            var raw = TinyAsrNative.tinyasr_load(asrPtr, (nuint)asrBytes.Length, vadPtr, (nuint)vadBytes.Length, errPtr, (nuint)errBuf.Length);
            if (raw == nint.Zero)
            {
                error = ReadNullTerminatedUtf8(errBuf);
                return new TinyAsrModelsHandle();
            }

            error = string.Empty;
            return new TinyAsrModelsHandle(raw);
        }
    }

    private static unsafe bool SetParagraphModel(TinyAsrModelsHandle handle, byte[] paraBytes, out string error)
    {
        Span<byte> errBuf = stackalloc byte[512];
        errBuf.Clear();

        fixed (byte* paraPtr = paraBytes)
        fixed (byte* errPtr = errBuf)
        {
            var ok = TinyAsrNative.tinyasr_set_para(handle.DangerousGetHandle(), paraPtr, (nuint)paraBytes.Length, errPtr, (nuint)errBuf.Length);
            error = ok == 1 ? string.Empty : ReadNullTerminatedUtf8(errBuf);
            return ok == 1;
        }
    }

    private static unsafe TinyAsrSession CreateSessionUnsafe(
        TinyAsrModelsHandle models,
        IReadOnlyList<string>? allowedLanguages,
        string? startLanguage,
        int beamWidth,
        bool lowCpu)
    {
        var langsBytes = EncodeNullTerminatedUtf8(allowedLanguages is { Count: > 0 } ? string.Join(',', allowedLanguages) : null);
        var startBytes = EncodeNullTerminatedUtf8(string.IsNullOrWhiteSpace(startLanguage) ? null : startLanguage);

        fixed (byte* langsPtr = langsBytes)
        fixed (byte* startPtr = startBytes)
        {
            var raw = TinyAsrNative.tinyasr_session_new(
                models.DangerousGetHandle(),
                langsBytes is null ? null : langsPtr,
                startBytes is null ? null : startPtr,
                nint.Zero,
                (uint)Math.Max(0, beamWidth),
                lowCpu ? 1 : 0);

            if (raw == nint.Zero)
            {
                throw new InvalidOperationException("Failed to create TinyASR streaming session.");
            }

            return new TinyAsrSession(new TinyAsrSessionHandle(raw, models));
        }
    }

    private static unsafe TinyAsrFileHandle CreateFileHandle(
        TinyAsrModelsHandle models,
        float[] pcm,
        IReadOnlyList<string>? allowedLanguages,
        int beamWidth)
    {
        var langsBytes = EncodeNullTerminatedUtf8(allowedLanguages is { Count: > 0 } ? string.Join(',', allowedLanguages) : null);
        fixed (float* pcmPtr = pcm)
        fixed (byte* langsPtr = langsBytes)
        {
            var raw = TinyAsrNative.tinyasr_file_new(
                models.DangerousGetHandle(),
                pcmPtr,
                (nuint)pcm.Length,
                langsBytes is null ? null : langsPtr,
                (uint)Math.Max(0, beamWidth));

            if (raw == nint.Zero)
            {
                throw new InvalidOperationException("Failed to create TinyASR file transcription handle.");
            }

            return new TinyAsrFileHandle(raw, models);
        }
    }

    private static byte[]? EncodeNullTerminatedUtf8(string? value)
    {
        if (value is null) return null;
        var count = Encoding.UTF8.GetByteCount(value);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(value, bytes);
        bytes[count] = 0;
        return bytes;
    }

    private static string ReadNullTerminatedUtf8(ReadOnlySpan<byte> buffer)
    {
        var nullIdx = buffer.IndexOf((byte)0);
        var slice = nullIdx >= 0 ? buffer[..nullIdx] : buffer;
        var text = Encoding.UTF8.GetString(slice);
        return string.IsNullOrWhiteSpace(text) ? "Unknown native error." : text;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unload();
    }

    private sealed class TinyAsrSession : ISpeechSession
    {
        private readonly TinyAsrSessionHandle _handle;
        private bool _disposed;

        public TinyAsrSession(TinyAsrSessionHandle handle)
        {
            _handle = handle;
        }

        public string CurrentLanguage
        {
            get
            {
                if (_disposed || _handle.IsInvalid) return string.Empty;
                var ptr = TinyAsrNative.tinyasr_session_lang(_handle.DangerousGetHandle());
                return Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
            }
        }

        public unsafe IReadOnlyList<SpeechSessionEvent> Push(ReadOnlySpan<float> pcm16kMono)
        {
            if (_disposed || _handle.IsInvalid || pcm16kMono.IsEmpty)
            {
                return [];
            }

            fixed (float* ptr = pcm16kMono)
            {
                var jsonPtr = TinyAsrNative.tinyasr_session_push(_handle.DangerousGetHandle(), ptr, (nuint)pcm16kMono.Length);
                return TinyAsrEventParser.ParseSessionEvents(Marshal.PtrToStringUTF8(jsonPtr));
            }
        }

        public IReadOnlyList<SpeechSessionEvent> Finish()
        {
            if (_disposed || _handle.IsInvalid)
            {
                return [];
            }

            var jsonPtr = TinyAsrNative.tinyasr_session_finish(_handle.DangerousGetHandle());
            return TinyAsrEventParser.ParseSessionEvents(Marshal.PtrToStringUTF8(jsonPtr));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _handle.Dispose();
        }
    }
}

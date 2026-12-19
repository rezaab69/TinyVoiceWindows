using System.Runtime.InteropServices;

namespace TinyVoice.Engine.TinyAsr;

/// <summary>
/// Direct P/Invoke bindings to the official TinyASR and TinyLID C ABI (tinyasr.dll).
/// Matches native/tinyasr/include/tinyasr.h and include/tinylid.h (API version 9).
/// </summary>
internal static unsafe class TinyAsrNative
{
    public const string LibraryName = "tinyasr";

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint tinyasr_version();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_load(
        byte* asr, nuint asrLen,
        byte* vad, nuint vadLen,
        byte* err, nuint errLen);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int tinyasr_set_para(
        nint models,
        byte* para, nuint paraLen,
        byte* err, nuint errLen);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinyasr_free(nint models);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinyasr_set_threads(nint models, uint threads);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint tinyasr_chunk_ms(nint models);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint tinyasr_lang_count(nint models);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_lang(nint models, uint index);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_session_new(
        nint models,
        byte* langList,
        byte* startLang,
        nint clockCallback,
        uint beam,
        int lowCpu);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_session_push(nint session, float* pcm, nuint count);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_session_finish(nint session);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_session_lang(nint session);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinyasr_session_free(nint session);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_file_new(
        nint models,
        float* pcm,
        nuint count,
        byte* langList,
        uint beam);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_file_lang(nint file);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinyasr_file_next(nint file);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern float tinyasr_file_progress(nint file);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinyasr_file_free(nint file);

    // --- TinyLID (spoken language identification) ---

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinylid_load(byte* model, nuint len);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinylid_free(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint tinylid_num_languages(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint tinylid_language(nint model, uint index);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void tinylid_set_threads(nint model, uint threads);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int tinylid_set_vad(nint model, byte* vad, nuint len);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern long tinylid_speech(nint model, float* audio, nuint count, float* outAudio);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int tinylid_predict(
        nint model, float* audio, nuint count, uint sampleRate, int exact, float* probsOut);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int tinylid_predict_parallel(
        nint model, float* audio, nuint count, uint sampleRate, int exact, float* probsOut);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int tinylid_restrict(
        nint model, float* probs, byte* langs, float* outProbs);
}

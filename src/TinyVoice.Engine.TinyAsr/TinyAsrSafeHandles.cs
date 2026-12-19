using Microsoft.Win32.SafeHandles;

namespace TinyVoice.Engine.TinyAsr;

internal sealed class TinyAsrModelsHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public TinyAsrModelsHandle() : base(ownsHandle: true) { }
    public TinyAsrModelsHandle(nint existingHandle) : base(ownsHandle: true) => SetHandle(existingHandle);

    protected override bool ReleaseHandle()
    {
        TinyAsrNative.tinyasr_free(handle);
        return true;
    }
}

internal sealed class TinyAsrSessionHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private TinyAsrModelsHandle? _parentRef;

    public TinyAsrSessionHandle(nint handle, TinyAsrModelsHandle parent) : base(ownsHandle: true)
    {
        var success = false;
        parent.DangerousAddRef(ref success);
        if (!success)
        {
            TinyAsrNative.tinyasr_session_free(handle);
            throw new ObjectDisposedException(nameof(TinyAsrModelsHandle));
        }

        _parentRef = parent;
        SetHandle(handle);
    }

    protected override bool ReleaseHandle()
    {
        TinyAsrNative.tinyasr_session_free(handle);
        _parentRef?.DangerousRelease();
        _parentRef = null;
        return true;
    }
}

internal sealed class TinyAsrFileHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private TinyAsrModelsHandle? _parentRef;

    public TinyAsrFileHandle(nint handle, TinyAsrModelsHandle parent) : base(ownsHandle: true)
    {
        var success = false;
        parent.DangerousAddRef(ref success);
        if (!success)
        {
            TinyAsrNative.tinyasr_file_free(handle);
            throw new ObjectDisposedException(nameof(TinyAsrModelsHandle));
        }

        _parentRef = parent;
        SetHandle(handle);
    }

    protected override bool ReleaseHandle()
    {
        TinyAsrNative.tinyasr_file_free(handle);
        _parentRef?.DangerousRelease();
        _parentRef = null;
        return true;
    }
}

internal sealed class TinyLidModelHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public TinyLidModelHandle() : base(ownsHandle: true) { }
    public TinyLidModelHandle(nint handle) : base(ownsHandle: true) => SetHandle(handle);

    protected override bool ReleaseHandle()
    {
        TinyAsrNative.tinylid_free(handle);
        return true;
    }
}

using System;
using System.Runtime.InteropServices;

namespace CrispShot.Features.Recording.MediaFoundation;

// Hand-declared Media Foundation interop (mfobjects.h, mfidl.h, mfreadwrite.h).
//
// .NET COM interop does not support interface inheritance, so every interface repeats the
// IMFAttributes slots in their exact vtable order. Slots we never call are declared as
// parameterless placeholders (one method per slot, named after the real method): the CLR
// lays out a [ComImport] vtable strictly by declaration order, so a placeholder reserves its
// slot no matter what its signature says. The "_VtblGapN_M" naming trick is not used on
// purpose: the runtime only honours it for methods flagged RTSpecialName, which C# source
// cannot emit, so a gap declared that way would silently shift every later slot.
//
// Every method that is called is [PreserveSig] and returns the HRESULT, so failures can name
// the call and the code instead of surfacing as a bare COMException.

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFAttributes
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    [PreserveSig] int GetUINT32(ref Guid key, out int value);
    [PreserveSig] int GetUINT64(ref Guid key, out long value);
    void GetDouble();
    [PreserveSig] int GetGUID(ref Guid key, out Guid value);
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    [PreserveSig] int SetUINT32(ref Guid key, int value);
    [PreserveSig] int SetUINT64(ref Guid key, long value);
    void SetDouble();
    [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    // IMFAttributes
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    [PreserveSig] int GetUINT32(ref Guid key, out int value);
    [PreserveSig] int GetUINT64(ref Guid key, out long value);
    void GetDouble();
    [PreserveSig] int GetGUID(ref Guid key, out Guid value);
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    [PreserveSig] int SetUINT32(ref Guid key, int value);
    [PreserveSig] int SetUINT64(ref Guid key, long value);
    void SetDouble();
    [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    // IMFMediaType
    void GetMajorType();
    void IsCompressedFormat();
    void IsEqual();
    void GetRepresentation();
    void FreeRepresentation();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    // IMFAttributes
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    void GetUINT32();
    void GetUINT64();
    void GetDouble();
    void GetGUID();
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    void SetUINT32();
    void SetUINT64();
    void SetDouble();
    void SetGUID();
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    // IMFSample
    void GetSampleFlags();
    void SetSampleFlags();
    [PreserveSig] int GetSampleTime(out long time);
    [PreserveSig] int SetSampleTime(long time);
    [PreserveSig] int GetSampleDuration(out long duration);
    [PreserveSig] int SetSampleDuration(long duration);
    void GetBufferCount();
    void GetBufferByIndex();
    [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
    void RemoveBufferByIndex();
    void RemoveAllBuffers();
    void GetTotalLength();
    void CopyToBuffer();
}

[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
    [PreserveSig] int Unlock();
    [PreserveSig] int GetCurrentLength(out int length);
    [PreserveSig] int SetCurrentLength(int length);
    [PreserveSig] int GetMaxLength(out int length);
}

[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSinkWriter
{
    [PreserveSig] int AddStream(IMFMediaType targetType, out int streamIndex);
    [PreserveSig] int SetInputMediaType(int streamIndex, IMFMediaType inputType, IMFAttributes? encodingParameters);
    [PreserveSig] int BeginWriting();
    [PreserveSig] int WriteSample(int streamIndex, IMFSample sample);
    void SendStreamTick();
    void PlaceMarker();
    void NotifyEndOfSegment();
    void Flush();
    // IMFSinkWriter::Finalize; renamed because a C# method called Finalize means a destructor.
    [PreserveSig] int FinalizeWriting();
    void GetServiceForStream();
    void GetStatistics();
}

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReader
{
    void GetStreamSelection();
    [PreserveSig] int SetStreamSelection(int streamIndex, [MarshalAs(UnmanagedType.Bool)] bool selected);
    void GetNativeMediaType();
    [PreserveSig] int GetCurrentMediaType(int streamIndex, out IMFMediaType mediaType);
    [PreserveSig] int SetCurrentMediaType(int streamIndex, IntPtr reserved, IMFMediaType mediaType);
    void SetCurrentPosition();
    [PreserveSig] int ReadSample(int streamIndex, int controlFlags, out int actualStreamIndex, out int streamFlags,
        out long timestamp, out IMFSample? sample);
    void Flush();
    void GetServiceForStream();
    void GetPresentationAttribute();
}

internal static class MfNative
{
    /// <summary>MF_VERSION for the Windows 7+ SDK: (MF_SDK_VERSION 0x0002 &lt;&lt; 16) | MF_API_VERSION 0x0070.</summary>
    public const int MF_VERSION = 0x00020070;
    /// <summary>MFSTARTUP_NOSOCKET (= LITE): skip the network stack, which a local file writer never needs.</summary>
    public const int MFSTARTUP_NOSOCKET = 0x1;

    public const int MF_SOURCE_READER_FIRST_VIDEO_STREAM = unchecked((int)0xFFFFFFFC);
    public const int MF_SOURCE_READER_ALL_STREAMS = unchecked((int)0xFFFFFFFE);
    public const int MF_SOURCE_READERF_ERROR = 0x1;
    public const int MF_SOURCE_READERF_ENDOFSTREAM = 0x2;
    public const int MFVideoInterlace_Progressive = 2;

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateMediaType(out IMFMediaType mediaType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateSample(out IMFSample sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateMemoryBuffer(int maxLength, out IMFMediaBuffer buffer);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateAttributes(out IMFAttributes attributes, int initialSize);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int MFCreateSinkWriterFromURL(string outputUrl, IntPtr byteStream, IMFAttributes? attributes,
        out IMFSinkWriter sinkWriter);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes? attributes, out IMFSourceReader sourceReader);

    /// <summary>Releases an RCW now instead of at the next GC (frame buffers are megabytes each).</summary>
    public static void Release(object? com)
    {
        if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
    }

    /// <summary>Packs two 32-bit values the way MFSetAttributeSize / MFSetAttributeRatio do.</summary>
    public static long Pack(int high, int low) => (long)high << 32 | (uint)low;

    public static (int High, int Low) Unpack(long value) => ((int)(value >> 32), (int)(value & 0xFFFFFFFF));
}

/// <summary>Attribute keys and values (mfapi.h, mfreadwrite.h, mftransform.h).</summary>
internal static class MfGuids
{
    public static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MF_MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MF_MT_ALL_SAMPLES_INDEPENDENT = new Guid("c9173739-5e56-461c-b713-46fb995cb95f");

    public static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00aa00389b71");
    public static readonly Guid MFVideoFormat_H264 = new Guid("34363248-0000-0010-8000-00aa00389b71");
    public static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00aa00389b71");

    public static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
    public static readonly Guid MF_TRANSCODE_CONTAINERTYPE = new Guid("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    public static readonly Guid MFTranscodeContainerType_MPEG4 = new Guid("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    public static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    public static readonly Guid MF_SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3");
}

/// <summary>A failed Media Foundation call: which one, and its HRESULT.</summary>
internal sealed class MediaFoundationException : Exception
{
    public MediaFoundationException(string call, int hresult)
        : base(call + " failed with 0x" + hresult.ToString("X8") + Describe(hresult) + ".")
    {
        Call = call;
        HResult = hresult;
    }

    public MediaFoundationException(string call, Exception inner)
        : base(call + " failed: " + inner.GetType().Name + " (0x" + inner.HResult.ToString("X8") + ") " + inner.Message, inner)
    {
        Call = call;
        HResult = inner.HResult;
    }

    public string Call { get; }

    public static void Check(int hr, string call)
    {
        if (hr < 0) throw new MediaFoundationException(call, hr);
    }

    private static string Describe(int hr) => unchecked((uint)hr) switch
    {
        0x80004001 => " (E_NOTIMPL)",
        0x80004002 => " (E_NOINTERFACE)",
        0x80004005 => " (E_FAIL)",
        0x80070057 => " (E_INVALIDARG)",
        0x8007000E => " (E_OUTOFMEMORY)",
        0xC00D36B0 => " (MF_E_PLATFORM_NOT_INITIALIZED)",
        0xC00D36B1 => " (MF_E_BUFFERTOOSMALL)",
        0xC00D36B2 => " (MF_E_INVALIDREQUEST)",
        0xC00D36B4 => " (MF_E_INVALIDMEDIATYPE)",
        0xC00D36B9 => " (MF_E_NO_MORE_TYPES)",
        0xC00D36C4 => " (MF_E_UNSUPPORTED_BYTESTREAM_TYPE)",
        0xC00D3E85 => " (MF_E_SHUTDOWN)",
        0xC00D5212 => " (MF_E_TOPO_CODEC_NOT_FOUND)",
        _ => "",
    };
}

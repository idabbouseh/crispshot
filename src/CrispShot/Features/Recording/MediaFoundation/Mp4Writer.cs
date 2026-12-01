using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Platform;

namespace CrispShot.Features.Recording.MediaFoundation;

/// <summary>
/// H.264 in MP4 through the Media Foundation Sink Writer. Input is RGB32 with a positive default
/// stride (top-down rows, B G R X bytes, exactly a GDI 32-bit DIB); the sink writer inserts the
/// colour converter in front of the encoder. Each sample is written when the next one arrives,
/// so its duration is the true gap. WriteSample blocks while the encoder is behind (throttling is
/// left on on purpose), which makes the recorder's frame queue drop frames instead of letting
/// Media Foundation buffer without bound. Create, use and dispose on one MTA thread.
/// </summary>
internal sealed class Mp4Writer : IFrameSink
{
    private readonly string _path;
    private readonly int _frameBytes;
    private bool _started;
    private IMFSinkWriter? _writer;
    private int _stream;
    private IMFSample? _pending;
    private IMFMediaBuffer? _pendingBuffer;
    private long _pendingTime;
    private bool _finished;

    private Mp4Writer(string path, SizeI size, int fps, int bitrate, bool allowHardware)
    {
        _path = path;
        Size = size;
        _frameBytes = size.Width * size.Height * 4;
        Description = "H.264 " + size.Width + "x" + size.Height + " at " + fps + " fps, " + bitrate / 1000 + " kbit/s, "
            + (allowHardware ? "hardware encoder allowed" : "software encoder");
        MediaFoundationException.Check(MfNative.MFStartup(MfNative.MF_VERSION, MfNative.MFSTARTUP_NOSOCKET), "MFStartup");
        _started = true;
        try
        {
            Open(size, fps, bitrate, allowHardware);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public RecordingFormat Format => RecordingFormat.Mp4;
    public SizeI Size { get; }
    public string Description { get; }
    public int FramesWritten { get; private set; }

    /// <summary>
    /// Opens the writer, trying hardware encoders first and the software encoder second. Width and
    /// height must be even. Throws <see cref="MediaFoundationException"/> naming the failing call
    /// (or <see cref="DllNotFoundException"/> on Windows N editions without Media Foundation).
    /// </summary>
    public static Mp4Writer Create(string path, SizeI size, int fps, int bitrate)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
            throw new InvalidOperationException("Media Foundation must run on an MTA thread.");
        if (size.Width <= 0 || size.Height <= 0 || size.Width % 2 != 0 || size.Height % 2 != 0)
            throw new ArgumentException("H.264 needs a positive, even width and height; got " + size.Width + "x" + size.Height + ".", nameof(size));
        try
        {
            return new Mp4Writer(path, size, fps, bitrate, allowHardware: true);
        }
        catch (MediaFoundationException hardware)
        {
            Log.Warn("MP4 writer with hardware encoders failed (" + hardware.Message + "); trying the software encoder.");
            TryDelete(path);
            try
            {
                return new Mp4Writer(path, size, fps, bitrate, allowHardware: false);
            }
            catch (MediaFoundationException software)
            {
                TryDelete(path);
                throw new MediaFoundationException(software.Call + " (hardware attempt: " + hardware.Message.TrimEnd('.') + ")", software.HResult);
            }
        }
    }

    /// <summary>Bit rate for a quality setting: bits per pixel per frame, clamped to sane limits.</summary>
    public static int BitrateFor(SizeI size, int fps, RecordingQuality quality)
    {
        double bitsPerPixel = quality switch
        {
            RecordingQuality.Low => 0.05,
            RecordingQuality.High => 0.2,
            _ => 0.1,
        };
        double bitrate = (double)size.Width * size.Height * fps * bitsPerPixel;
        return (int)Math.Max(500_000, Math.Min(50_000_000, bitrate));
    }

    private void Open(SizeI size, int fps, int bitrate, bool allowHardware)
    {
        IMFAttributes? attributes = null;
        IMFMediaType? output = null, input = null;
        try
        {
            MediaFoundationException.Check(MfNative.MFCreateAttributes(out attributes, 2), "MFCreateAttributes");
            var key = MfGuids.MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS;
            MediaFoundationException.Check(attributes.SetUINT32(ref key, allowHardware ? 1 : 0), "IMFAttributes::SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS)");
            key = MfGuids.MF_TRANSCODE_CONTAINERTYPE;
            var container = MfGuids.MFTranscodeContainerType_MPEG4;
            MediaFoundationException.Check(attributes.SetGUID(ref key, ref container), "IMFAttributes::SetGUID(MF_TRANSCODE_CONTAINERTYPE)");

            MediaFoundationException.Check(MfNative.MFCreateSinkWriterFromURL(_path, IntPtr.Zero, attributes, out var writer), "MFCreateSinkWriterFromURL");
            _writer = writer;

            MediaFoundationException.Check(MfNative.MFCreateMediaType(out output), "MFCreateMediaType(output)");
            SetGuid(output, MfGuids.MF_MT_MAJOR_TYPE, MfGuids.MFMediaType_Video, "output MF_MT_MAJOR_TYPE");
            SetGuid(output, MfGuids.MF_MT_SUBTYPE, MfGuids.MFVideoFormat_H264, "output MF_MT_SUBTYPE");
            SetUInt32(output, MfGuids.MF_MT_AVG_BITRATE, bitrate, "output MF_MT_AVG_BITRATE");
            SetUInt32(output, MfGuids.MF_MT_INTERLACE_MODE, MfNative.MFVideoInterlace_Progressive, "output MF_MT_INTERLACE_MODE");
            SetUInt64(output, MfGuids.MF_MT_FRAME_SIZE, MfNative.Pack(size.Width, size.Height), "output MF_MT_FRAME_SIZE");
            SetUInt64(output, MfGuids.MF_MT_FRAME_RATE, MfNative.Pack(fps, 1), "output MF_MT_FRAME_RATE");
            SetUInt64(output, MfGuids.MF_MT_PIXEL_ASPECT_RATIO, MfNative.Pack(1, 1), "output MF_MT_PIXEL_ASPECT_RATIO");
            MediaFoundationException.Check(writer.AddStream(output, out _stream), "IMFSinkWriter::AddStream");

            MediaFoundationException.Check(MfNative.MFCreateMediaType(out input), "MFCreateMediaType(input)");
            SetGuid(input, MfGuids.MF_MT_MAJOR_TYPE, MfGuids.MFMediaType_Video, "input MF_MT_MAJOR_TYPE");
            SetGuid(input, MfGuids.MF_MT_SUBTYPE, MfGuids.MFVideoFormat_RGB32, "input MF_MT_SUBTYPE");
            SetUInt32(input, MfGuids.MF_MT_INTERLACE_MODE, MfNative.MFVideoInterlace_Progressive, "input MF_MT_INTERLACE_MODE");
            SetUInt64(input, MfGuids.MF_MT_FRAME_SIZE, MfNative.Pack(size.Width, size.Height), "input MF_MT_FRAME_SIZE");
            SetUInt64(input, MfGuids.MF_MT_FRAME_RATE, MfNative.Pack(fps, 1), "input MF_MT_FRAME_RATE");
            SetUInt64(input, MfGuids.MF_MT_PIXEL_ASPECT_RATIO, MfNative.Pack(1, 1), "input MF_MT_PIXEL_ASPECT_RATIO");
            // Without a stride attribute RGB is taken as bottom-up (the DIB convention); a positive
            // stride says top-down, which is how the grabber's DIB section is laid out.
            SetUInt32(input, MfGuids.MF_MT_DEFAULT_STRIDE, size.Width * 4, "input MF_MT_DEFAULT_STRIDE");
            SetUInt32(input, MfGuids.MF_MT_ALL_SAMPLES_INDEPENDENT, 1, "input MF_MT_ALL_SAMPLES_INDEPENDENT");
            MediaFoundationException.Check(writer.SetInputMediaType(_stream, input, null), "IMFSinkWriter::SetInputMediaType");

            MediaFoundationException.Check(writer.BeginWriting(), "IMFSinkWriter::BeginWriting");
        }
        catch (InvalidCastException ex)
        {
            // A QueryInterface for one of the declared IIDs failed.
            throw new MediaFoundationException("Media Foundation interface cast", ex);
        }
        finally
        {
            MfNative.Release(input);
            MfNative.Release(output);
            MfNative.Release(attributes);
        }
    }

    public void WriteFrame(byte[] bgra, TimeSpan timestamp)
    {
        if (_writer == null || _finished) throw new InvalidOperationException("The MP4 writer is closed.");
        if (bgra.Length < _frameBytes) throw new ArgumentException("The frame is smaller than the video size.", nameof(bgra));
        IMFMediaBuffer? buffer = null;
        IMFSample? sample = null;
        try
        {
            MediaFoundationException.Check(MfNative.MFCreateMemoryBuffer(_frameBytes, out buffer), "MFCreateMemoryBuffer");
            MediaFoundationException.Check(buffer.Lock(out IntPtr data, out _, out _), "IMFMediaBuffer::Lock");
            try
            {
                Marshal.Copy(bgra, 0, data, _frameBytes);
            }
            finally
            {
                buffer.Unlock();
            }
            MediaFoundationException.Check(buffer.SetCurrentLength(_frameBytes), "IMFMediaBuffer::SetCurrentLength");
            MediaFoundationException.Check(MfNative.MFCreateSample(out sample), "MFCreateSample");
            MediaFoundationException.Check(sample.AddBuffer(buffer), "IMFSample::AddBuffer");
            MediaFoundationException.Check(sample.SetSampleTime(timestamp.Ticks), "IMFSample::SetSampleTime");

            if (_pending != null) WritePending(timestamp.Ticks);
            _pending = sample;
            _pendingBuffer = buffer;
            _pendingTime = timestamp.Ticks;
            sample = null;
            buffer = null;
        }
        finally
        {
            MfNative.Release(sample);
            MfNative.Release(buffer);
        }
    }

    public void Finish(TimeSpan end)
    {
        if (_writer == null || _finished) return;
        _finished = true;
        if (_pending != null) WritePending(Math.Max(end.Ticks, _pendingTime + TimeSpan.TicksPerMillisecond));
        MediaFoundationException.Check(_writer.FinalizeWriting(), "IMFSinkWriter::Finalize");
    }

    private void WritePending(long nextTime)
    {
        try
        {
            // 100 ns units, like TimeSpan ticks.
            MediaFoundationException.Check(_pending!.SetSampleDuration(nextTime - _pendingTime), "IMFSample::SetSampleDuration");
            MediaFoundationException.Check(_writer!.WriteSample(_stream, _pending), "IMFSinkWriter::WriteSample");
            FramesWritten++;
        }
        finally
        {
            MfNative.Release(_pending);
            MfNative.Release(_pendingBuffer);
            _pending = null;
            _pendingBuffer = null;
        }
    }

    public void Dispose()
    {
        MfNative.Release(_pending);
        MfNative.Release(_pendingBuffer);
        _pending = null;
        _pendingBuffer = null;
        MfNative.Release(_writer);
        _writer = null;
        if (_started)
        {
            _started = false;
            MfNative.MFShutdown();
        }
    }

    private static void SetGuid(IMFMediaType type, Guid key, Guid value, string what) =>
        MediaFoundationException.Check(type.SetGUID(ref key, ref value), "IMFMediaType::SetGUID(" + what + ")");

    private static void SetUInt32(IMFMediaType type, Guid key, int value, string what) =>
        MediaFoundationException.Check(type.SetUINT32(ref key, value), "IMFMediaType::SetUINT32(" + what + ")");

    private static void SetUInt64(IMFMediaType type, Guid key, long value, string what) =>
        MediaFoundationException.Check(type.SetUINT64(ref key, value), "IMFMediaType::SetUINT64(" + what + ")");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

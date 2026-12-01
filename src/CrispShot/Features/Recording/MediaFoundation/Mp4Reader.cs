using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Imaging;

namespace CrispShot.Features.Recording.MediaFoundation;

/// <summary>What the Source Reader decoded from an MP4 (self-test verification only).</summary>
internal sealed class Mp4ReadResult
{
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>The decoder's MF_MT_DEFAULT_STRIDE; null when it did not say (then rows were
    /// read bottom-up, the RGB default).</summary>
    public int? Stride { get; set; }
    public int FrameCount { get; set; }
    public TimeSpan LastTimestamp { get; set; }
    public List<PixelBuffer> Frames { get; } = new List<PixelBuffer>();
    public string Notes { get; set; } = "";
}

/// <summary>
/// Decodes an MP4 back to RGB32 with the Media Foundation Source Reader, so the self-tests can
/// check orientation and channel order of what the writer produced. Must run on an MTA thread.
/// </summary>
internal static class Mp4Reader
{
    public static Mp4ReadResult Read(string path, int keepFrames)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
            throw new InvalidOperationException("Media Foundation must run on an MTA thread.");
        MediaFoundationException.Check(MfNative.MFStartup(MfNative.MF_VERSION, MfNative.MFSTARTUP_NOSOCKET), "MFStartup");
        try
        {
            // The plain video-processing flag is the documented way to get RGB32 out of the
            // H.264 decoder; the advanced one is the Windows 8+ variant. Try both.
            MediaFoundationException? last = null;
            foreach (var flag in new[] { MfGuids.MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, MfGuids.MF_SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING })
            {
                try
                {
                    return ReadWith(path, keepFrames, flag);
                }
                catch (MediaFoundationException ex)
                {
                    last = ex;
                }
            }
            throw last!;
        }
        finally
        {
            MfNative.MFShutdown();
        }
    }

    private static Mp4ReadResult ReadWith(string path, int keepFrames, Guid processingFlag)
    {
        IMFAttributes? attributes = null;
        IMFSourceReader? reader = null;
        IMFMediaType? wanted = null, current = null;
        var result = new Mp4ReadResult();
        try
        {
            MediaFoundationException.Check(MfNative.MFCreateAttributes(out attributes, 1), "MFCreateAttributes");
            MediaFoundationException.Check(attributes.SetUINT32(ref processingFlag, 1), "IMFAttributes::SetUINT32(video processing)");
            MediaFoundationException.Check(MfNative.MFCreateSourceReaderFromURL(path, attributes, out reader), "MFCreateSourceReaderFromURL");
            MediaFoundationException.Check(reader.SetStreamSelection(MfNative.MF_SOURCE_READER_ALL_STREAMS, false), "IMFSourceReader::SetStreamSelection(all, false)");
            MediaFoundationException.Check(reader.SetStreamSelection(MfNative.MF_SOURCE_READER_FIRST_VIDEO_STREAM, true), "IMFSourceReader::SetStreamSelection(video, true)");

            MediaFoundationException.Check(MfNative.MFCreateMediaType(out wanted), "MFCreateMediaType");
            var key = MfGuids.MF_MT_MAJOR_TYPE;
            var value = MfGuids.MFMediaType_Video;
            MediaFoundationException.Check(wanted.SetGUID(ref key, ref value), "IMFMediaType::SetGUID(MF_MT_MAJOR_TYPE)");
            key = MfGuids.MF_MT_SUBTYPE;
            value = MfGuids.MFVideoFormat_RGB32;
            MediaFoundationException.Check(wanted.SetGUID(ref key, ref value), "IMFMediaType::SetGUID(MF_MT_SUBTYPE)");
            MediaFoundationException.Check(reader.SetCurrentMediaType(MfNative.MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, wanted),
                "IMFSourceReader::SetCurrentMediaType(RGB32)");

            MediaFoundationException.Check(reader.GetCurrentMediaType(MfNative.MF_SOURCE_READER_FIRST_VIDEO_STREAM, out current),
                "IMFSourceReader::GetCurrentMediaType");
            key = MfGuids.MF_MT_FRAME_SIZE;
            MediaFoundationException.Check(current.GetUINT64(ref key, out long size), "IMFMediaType::GetUINT64(MF_MT_FRAME_SIZE)");
            (result.Width, result.Height) = MfNative.Unpack(size);
            key = MfGuids.MF_MT_DEFAULT_STRIDE;
            if (current.GetUINT32(ref key, out int stride) >= 0) result.Stride = stride;

            while (true)
            {
                MediaFoundationException.Check(reader.ReadSample(MfNative.MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, out _, out int flags, out long time, out var sample),
                    "IMFSourceReader::ReadSample");
                try
                {
                    if ((flags & MfNative.MF_SOURCE_READERF_ERROR) != 0) throw new MediaFoundationException("IMFSourceReader::ReadSample (stream error flag)", unchecked((int)0x80004005));
                    if (sample != null)
                    {
                        result.FrameCount++;
                        result.LastTimestamp = TimeSpan.FromTicks(time);
                        if (result.Frames.Count < keepFrames) result.Frames.Add(ToPixels(sample, result));
                    }
                    if ((flags & MfNative.MF_SOURCE_READERF_ENDOFSTREAM) != 0) break;
                }
                finally
                {
                    MfNative.Release(sample);
                }
            }
            return result;
        }
        catch (InvalidCastException ex)
        {
            throw new MediaFoundationException("Media Foundation interface cast", ex);
        }
        finally
        {
            MfNative.Release(current);
            MfNative.Release(wanted);
            MfNative.Release(reader);
            MfNative.Release(attributes);
        }
    }

    private static PixelBuffer ToPixels(IMFSample sample, Mp4ReadResult info)
    {
        IMFMediaBuffer? buffer = null;
        try
        {
            MediaFoundationException.Check(sample.ConvertToContiguousBuffer(out buffer), "IMFSample::ConvertToContiguousBuffer");
            MediaFoundationException.Check(buffer.Lock(out IntPtr data, out _, out int length), "IMFMediaBuffer::Lock");
            try
            {
                int w = info.Width, h = info.Height;
                int rowBytes = w * 4;
                int stride = info.Stride ?? -rowBytes;
                int pitch = Math.Abs(stride);
                if (pitch < rowBytes || (long)pitch * h > length)
                    throw new InvalidOperationException("Decoded buffer of " + length + " bytes does not hold " + w + "x" + h + " with stride " + stride + ".");
                var image = new PixelBuffer(w, h);
                for (int y = 0; y < h; y++)
                {
                    int srcRow = stride > 0 ? y : h - 1 - y;
                    Marshal.Copy(data + srcRow * pitch, image.Data, y * rowBytes, rowBytes);
                }
                ImageOps.MakeOpaque(image);
                return image;
            }
            finally
            {
                buffer.Unlock();
            }
        }
        finally
        {
            MfNative.Release(buffer);
        }
    }
}

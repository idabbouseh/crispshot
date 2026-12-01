using System;
using System.IO;
using CrispShot.Core.Geometry;
using CrispShot.Core.Gif;
using CrispShot.Core.Settings;

namespace CrispShot.Features.Recording;

/// <summary>
/// Where recorded frames go. Frames are BGRA (alpha ignored), top-down, stride = width * 4, with
/// timestamps in recording time (pauses excluded). Used from one background thread only.
/// </summary>
internal interface IFrameSink : IDisposable
{
    RecordingFormat Format { get; }
    SizeI Size { get; }
    /// <summary>For logs and the self-test report, for example "H.264, hardware encoder allowed".</summary>
    string Description { get; }
    int FramesWritten { get; }
    void WriteFrame(byte[] bgra, TimeSpan timestamp);
    /// <summary>Completes the file; the last frame lasts until <paramref name="end"/>.</summary>
    void Finish(TimeSpan end);
}

/// <summary>The GIF encoder from Core writing to a file.</summary>
internal sealed class GifFrameSink : IFrameSink
{
    private readonly GifEncoder _encoder;

    public GifFrameSink(string path, SizeI size)
    {
        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        try
        {
            _encoder = new GifEncoder(stream, size.Width, size.Height);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        Size = size;
    }

    public RecordingFormat Format => RecordingFormat.Gif;
    public SizeI Size { get; }
    public string Description => "GIF " + Size.Width + "x" + Size.Height;
    public int FramesWritten => _encoder.FrameCount;
    public int MergedFrames => _encoder.MergedFrames;

    public void WriteFrame(byte[] bgra, TimeSpan timestamp) => _encoder.AddFrame(bgra, timestamp);

    public void Finish(TimeSpan end) => _encoder.Finish(end);

    public void Dispose() => _encoder.Dispose();
}

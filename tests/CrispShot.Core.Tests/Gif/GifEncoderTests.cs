using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CrispShot.Core.Gif;
using Xunit;

namespace CrispShot.Tests.Gif;

public class GifEncoderTests
{
    private const int Background = 0x202020;

    private sealed class Frames
    {
        public readonly int W, H;
        public readonly List<(int[] Rgb, TimeSpan Time)> List = new List<(int[], TimeSpan)>();

        public Frames(int w, int h)
        {
            W = w;
            H = h;
        }

        public int[] New(int fill = Background)
        {
            var f = new int[W * H];
            for (int i = 0; i < f.Length; i++) f[i] = fill;
            return f;
        }

        public void Add(int[] rgb, double ms) => List.Add((rgb, TimeSpan.FromMilliseconds(ms)));
    }

    private static byte[] ToBgra(int[] rgb)
    {
        var b = new byte[rgb.Length * 4];
        for (int i = 0; i < rgb.Length; i++)
        {
            b[i * 4] = (byte)rgb[i];
            b[i * 4 + 1] = (byte)(rgb[i] >> 8);
            b[i * 4 + 2] = (byte)(rgb[i] >> 16);
            // Garbage alpha: the encoder must ignore it (GDI leaves 0, other sources 255).
            b[i * 4 + 3] = (byte)(i * 7);
        }
        return b;
    }

    private static (byte[] Bytes, GifEncoder Encoder) Encode(Frames frames, TimeSpan end)
    {
        var ms = new MemoryStream();
        var enc = new GifEncoder(ms, frames.W, frames.H, leaveOpen: true);
        var buffer = new byte[frames.W * frames.H * 4];
        foreach (var (rgb, time) in frames.List)
        {
            // Reuse one buffer like the recorder does: the encoder must copy what it keeps.
            Buffer.BlockCopy(ToBgra(rgb), 0, buffer, 0, buffer.Length);
            enc.AddFrame(buffer, time);
            Array.Clear(buffer, 0, buffer.Length);
        }
        enc.Finish(end);
        enc.Dispose();
        return (ms.ToArray(), enc);
    }

    private static void FillRect(int[] f, int w, int x0, int y0, int rw, int rh, int color)
    {
        for (int y = y0; y < y0 + rh; y++)
            for (int x = x0; x < x0 + rw; x++)
                f[y * w + x] = color;
    }

    [Fact]
    public void Header_size_loop_and_trailer()
    {
        var frames = new Frames(40, 30);
        frames.Add(frames.New(), 0);
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(500));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal("GIF89a", gif.Version);
        Assert.Equal(40, gif.Width);
        Assert.Equal(30, gif.Height);
        Assert.Equal(0, gif.LoopCount);
        Assert.True(gif.Trailer);
        Assert.Single(gif.Frames);
        Assert.Equal(50, gif.Frames[0].DelayCs);
    }

    [Fact]
    public void Flat_ui_colours_round_trip_exactly()
    {
        var frames = new Frames(64, 48);
        int[] palette = { 0xE5484D, 0x30A46C, 0x0090FF, 0xFFFFFF, 0xFEFEFE, 0x1B1B1B, 0xF3F3F3 };
        for (int i = 0; i < 6; i++)
        {
            var f = frames.New();
            for (int p = 0; p < f.Length; p++) f[p] = palette[(p / 7 + i) % palette.Length];
            frames.Add(f, i * 66.7);
        }
        var (bytes, enc) = Encode(frames, TimeSpan.FromMilliseconds(400));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(6, gif.Frames.Count);
        Assert.Equal(6, enc.FrameCount);
        for (int i = 0; i < 6; i++) Assert.Equal(frames.List[i].Rgb, gif.Frames[i].Canvas);
    }

    [Fact]
    public void Changed_frames_store_only_the_changed_box_with_transparency()
    {
        var frames = new Frames(100, 80);
        var a = frames.New();
        FillRect(a, 100, 10, 10, 20, 20, 0xFF0000);
        frames.Add(a, 0);
        var b = (int[])a.Clone();
        FillRect(b, 100, 50, 30, 10, 5, 0x00FF00);
        frames.Add(b, 100);
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(200));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(2, gif.Frames.Count);
        var second = gif.Frames[1];
        Assert.Equal((50, 30, 10, 5), (second.Left, second.Top, second.Width, second.Height));
        Assert.True(second.Transparent);
        Assert.Equal(1, second.Disposal);
        Assert.False(gif.Frames[0].Transparent);
        Assert.Equal(b, second.Canvas);
    }

    [Fact]
    public void Identical_frames_merge_into_the_previous_delay()
    {
        var frames = new Frames(32, 32);
        var a = frames.New();
        var b = frames.New(0x55AA55); // a cube colour, so it is exact
        frames.Add(a, 0);
        frames.Add((int[])a.Clone(), 100);
        frames.Add((int[])a.Clone(), 200);
        frames.Add(b, 300);
        var (bytes, enc) = Encode(frames, TimeSpan.FromMilliseconds(450));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(2, gif.Frames.Count);
        Assert.Equal(2, enc.MergedFrames);
        Assert.Equal(30, gif.Frames[0].DelayCs);
        Assert.Equal(15, gif.Frames[1].DelayCs);
        Assert.Equal(b, gif.Frames[1].Canvas);
    }

    [Fact]
    public void Delays_follow_true_timestamps_without_drift()
    {
        // 15 fps with jitter and dropped frames (gaps): each delay is the difference of rounded
        // absolute times, so the total equals the real duration.
        var frames = new Frames(16, 16);
        var rnd = new Random(3);
        double t = 0;
        var times = new List<double>();
        for (int i = 0; i < 60; i++)
        {
            times.Add(t);
            frames.Add(frames.New(0x010101 * (i % 200 + 10)), t);
            t += 66.67 + rnd.Next(-8, 9) + (i % 13 == 0 ? 133 : 0);
        }
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(t));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(60, gif.Frames.Count);
        Assert.Equal((int)Math.Round(t / 10), gif.Frames.Sum(f => f.DelayCs));
        int elapsed = 0;
        for (int i = 0; i < 60; i++)
        {
            Assert.InRange(elapsed * 10.0, times[i] - 5.01, times[i] + 5.01);
            elapsed += gif.Frames[i].DelayCs;
        }
    }

    [Fact]
    public void Frames_closer_than_two_centiseconds_are_spaced_but_total_is_kept()
    {
        var frames = new Frames(8, 8);
        frames.Add(frames.New(0x000010), 0);
        frames.Add(frames.New(0x000020), 5);
        frames.Add(frames.New(0x000030), 100);
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(200));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.All(gif.Frames, f => Assert.True(f.DelayCs >= GifEncoder.MinDelayCs));
        Assert.Equal(20, gif.Frames.Sum(f => f.DelayCs));
    }

    [Fact]
    public void Very_long_static_stretch_is_split_across_frames()
    {
        var frames = new Frames(4, 4);
        frames.Add(frames.New(), 0);
        var (bytes, _) = Encode(frames, TimeSpan.FromSeconds(1000));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.True(gif.Frames.Count >= 2);
        Assert.Equal(100000, gif.Frames.Sum(f => f.DelayCs));
        Assert.All(gif.Frames, f => Assert.InRange(f.DelayCs, GifEncoder.MinDelayCs, GifEncoder.MaxDelayCs));
        Assert.Equal(gif.Frames[0].Canvas, gif.Frames.Last().Canvas);
    }

    [Fact]
    public void Noisy_frames_exercise_dictionary_resets_and_map_to_nearest_colours()
    {
        // Random colours overflow the 4096-entry string table many times per frame.
        var frames = new Frames(200, 150);
        var rnd = new Random(11);
        for (int i = 0; i < 3; i++)
        {
            var f = frames.New();
            for (int p = 0; p < f.Length; p++) f[p] = rnd.Next(0x1000000);
            frames.Add(f, i * 100);
        }
        var (bytes, enc) = Encode(frames, TimeSpan.FromMilliseconds(300));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(3, gif.Frames.Count);
        var palette = enc.Palette!;
        for (int i = 0; i < 3; i++)
        {
            var src = frames.List[i].Rgb;
            var got = gif.Frames[i].Canvas;
            for (int p = 0; p < src.Length; p += 37)
            {
                int expected = palette[palette.Map(src[p])];
                Assert.Equal(expected, got[p]);
                Assert.True(Distance(src[p], got[p]) <= 3 * 64 * 64 + 4 * 64 * 64 + 2 * 64 * 64, "colour too far");
            }
        }
    }

    [Fact]
    public void Moving_square_animation_matches_every_frame()
    {
        var frames = new Frames(160, 90);
        for (int i = 0; i < 20; i++)
        {
            var f = frames.New(0xF3F3F3);
            FillRect(f, 160, 4, 4, 12, 12, 0xFFFFFF);
            FillRect(f, 160, 30, 30, 20, 20, 0xE5484D);
            FillRect(f, 160, 60, 30, 20, 20, 0x30A46C);
            FillRect(f, 160, 90, 30, 20, 20, 0x0090FF);
            FillRect(f, 160, i * 7, 70, 16, 10, 0x1B1B1B);
            frames.Add(f, i * 66.7);
        }
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(1400));
        var gif = ReferenceGifDecoder.Decode(bytes);
        Assert.Equal(20, gif.Frames.Count);
        for (int i = 0; i < 20; i++) Assert.Equal(frames.List[i].Rgb, gif.Frames[i].Canvas);
        Assert.True(gif.Frames.Skip(1).All(f => f.Height == 10 && f.Top == 70), "only the moving strip is stored");
    }

    [Fact]
    public void Gradient_is_approximated_closely()
    {
        var frames = new Frames(256, 4);
        var f = frames.New();
        for (int x = 0; x < 256; x++)
            for (int y = 0; y < 4; y++)
                f[y * 256 + x] = x << 16 | (255 - x) << 8 | (x / 2);
        frames.Add(f, 0);
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(100));
        var gif = ReferenceGifDecoder.Decode(bytes);
        var got = gif.Frames[0].Canvas;
        for (int p = 0; p < f.Length; p++) Assert.True(Channels(f[p], got[p]) <= 48, "channel error at " + p);
    }

    [Fact]
    public void Core_reader_agrees_with_the_reference_decoder()
    {
        var frames = new Frames(50, 40);
        for (int i = 0; i < 8; i++)
        {
            var f = frames.New();
            FillRect(f, 50, i * 5, 10, 6, 6, 0x00FF00);
            frames.Add(f, i * 70);
        }
        var (bytes, _) = Encode(frames, TimeSpan.FromMilliseconds(640));
        var reference = ReferenceGifDecoder.Decode(bytes);
        var info = GifReader.Read(new MemoryStream(bytes));
        Assert.Equal("GIF89a", info.Version);
        Assert.Equal((50, 40), (info.Width, info.Height));
        Assert.Equal(0, info.LoopCount);
        Assert.True(info.HasTrailer);
        Assert.Equal(256, info.GlobalColorTableSize);
        Assert.Equal(reference.Frames.Count, info.Frames.Count);
        for (int i = 0; i < info.Frames.Count; i++)
        {
            var a = info.Frames[i];
            var b = reference.Frames[i];
            Assert.Equal((b.Left, b.Top, b.Width, b.Height, b.DelayCs, b.Transparent), (a.Left, a.Top, a.Width, a.Height, a.DelayCs, a.HasTransparency));
        }
        Assert.Equal(64, info.TotalDelayCs);
    }

    [Fact]
    public void Reader_rejects_non_gif_data()
    {
        Assert.Throws<InvalidDataException>(() => GifReader.Read(new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7 })));
    }

    [Fact]
    public void Output_is_streamed_one_frame_behind()
    {
        var ms = new MemoryStream();
        using var enc = new GifEncoder(ms, 64, 64, leaveOpen: true);
        var frame = new byte[64 * 64 * 4];
        enc.AddFrame(frame, TimeSpan.Zero);
        long afterFirst = ms.Length;
        for (int i = 1; i < 10; i++)
        {
            frame[i * 4 * 70] = (byte)(i * 20);
            enc.AddFrame(frame, TimeSpan.FromMilliseconds(i * 100));
            Assert.True(ms.Length > afterFirst, "earlier frames are written out, not buffered");
            afterFirst = ms.Length;
        }
        enc.Finish(TimeSpan.FromSeconds(1));
        Assert.Equal(10, ReferenceGifDecoder.Decode(ms.ToArray()).Frames.Count);
    }

    [Fact]
    public void Finish_without_frames_writes_a_valid_file()
    {
        var ms = new MemoryStream();
        using (var enc = new GifEncoder(ms, 10, 10, leaveOpen: true)) enc.Finish(TimeSpan.FromMilliseconds(300));
        var gif = ReferenceGifDecoder.Decode(ms.ToArray());
        Assert.Single(gif.Frames);
        Assert.Equal(30, gif.Frames[0].DelayCs);
    }

    [Fact]
    public void Encodes_a_changing_720p_screen_in_real_time()
    {
        // 15 fps budget is 66 ms per frame; a whole-screen change every frame is the worst case.
        int w = 1280, h = 720;
        var ms = new MemoryStream();
        using var enc = new GifEncoder(ms, w, h, leaveOpen: true);
        var frame = new byte[w * h * 4];
        var rnd = new Random(5);
        var sw = new Stopwatch();
        for (int i = 0; i < 12; i++)
        {
            for (int y = 0; y < h; y++)
            {
                int color = (y / 16 + i) % 2 == 0 ? 0xF3F3F3 : 0x1B1B1B + i;
                for (int x = 0; x < w; x++)
                {
                    int c = x % 97 < 3 ? rnd.Next(0x1000000) : color;
                    int p = (y * w + x) * 4;
                    frame[p] = (byte)c;
                    frame[p + 1] = (byte)(c >> 8);
                    frame[p + 2] = (byte)(c >> 16);
                }
            }
            sw.Start();
            enc.AddFrame(frame, TimeSpan.FromMilliseconds(i * 66.7));
            sw.Stop();
        }
        enc.Finish(TimeSpan.FromSeconds(1));
        double perFrame = sw.Elapsed.TotalMilliseconds / 12;
        // Generous bound for slow CI machines; typical is well under 30 ms.
        Assert.True(perFrame < 250, "encoding took " + perFrame.ToString("0") + " ms per frame");
    }

    [Fact]
    public void Palette_keeps_frequent_colours_exact_and_never_maps_to_transparent()
    {
        var palette = GifPalette.FromColors(new[] { 0x123456, 0xFFFFFF, 0xFEFEFE });
        Assert.Equal(0x123456, palette[palette.Map(0x123456)]);
        Assert.Equal(0xFFFFFF, palette[palette.Map(unchecked((int)0xFFFFFFFF))]);
        Assert.Equal(0xFEFEFE, palette[palette.Map(0xFEFEFE)]);
        var rnd = new Random(1);
        for (int i = 0; i < 2000; i++) Assert.NotEqual(GifPalette.TransparentIndex, palette.Map(rnd.Next(0x1000000)));
        Assert.Equal(GifPalette.Size * 3, palette.ToColorTable().Length);
    }

    private static int Distance(int a, int b)
    {
        int dr = (a >> 16 & 255) - (b >> 16 & 255), dg = (a >> 8 & 255) - (b >> 8 & 255), db = (a & 255) - (b & 255);
        return 3 * dr * dr + 4 * dg * dg + 2 * db * db;
    }

    private static int Channels(int a, int b) =>
        Math.Max(Math.Abs((a >> 16 & 255) - (b >> 16 & 255)), Math.Max(Math.Abs((a >> 8 & 255) - (b >> 8 & 255)), Math.Abs((a & 255) - (b & 255))));
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CrispShot.Core.Gif;

/// <summary>One image of a GIF as stored: its rectangle and control-extension values.</summary>
public sealed class GifFrameInfo
{
    public int Left { get; internal set; }
    public int Top { get; internal set; }
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int DelayCs { get; internal set; }
    public int Disposal { get; internal set; }
    public bool HasTransparency { get; internal set; }
    public int TransparentIndex { get; internal set; }
    public bool HasLocalColorTable { get; internal set; }
    public bool Interlaced { get; internal set; }
    public int LzwMinCodeSize { get; internal set; }
    /// <summary>Length of the compressed image data, sub-block headers excluded.</summary>
    public int DataLength { get; internal set; }
}

/// <summary>
/// The structure of a GIF file without decoding pixels: size, colour table, loop count and every
/// frame with its delay. Used by the recording self-tests to check what the recorder wrote.
/// </summary>
public sealed class GifFileInfo
{
    public string Version { get; internal set; } = "";
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int GlobalColorTableSize { get; internal set; }
    /// <summary>NETSCAPE2.0 loop count: 0 = forever, null = no loop extension (plays once).</summary>
    public int? LoopCount { get; internal set; }
    public List<GifFrameInfo> Frames { get; } = new List<GifFrameInfo>();
    public bool HasTrailer { get; internal set; }

    public int TotalDelayCs
    {
        get
        {
            int sum = 0;
            foreach (var f in Frames) sum += f.DelayCs;
            return sum;
        }
    }
}

public static class GifReader
{
    public static GifFileInfo Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Parses the stream. Throws <see cref="InvalidDataException"/> on malformed data.</summary>
    public static GifFileInfo Read(Stream stream)
    {
        var r = new Reader(stream);
        var info = new GifFileInfo { Version = Encoding.ASCII.GetString(r.Bytes(6)) };
        if (info.Version != "GIF87a" && info.Version != "GIF89a") throw new InvalidDataException("Not a GIF file.");
        info.Width = r.UInt16();
        info.Height = r.UInt16();
        int packed = r.Byte();
        r.Byte(); // background index
        r.Byte(); // aspect
        if ((packed & 0x80) != 0)
        {
            info.GlobalColorTableSize = 2 << (packed & 7);
            r.Skip(info.GlobalColorTableSize * 3);
        }

        GifFrameInfo? control = null;
        while (true)
        {
            int block = r.TryByte();
            if (block < 0) break;
            if (block == 0x3B)
            {
                info.HasTrailer = true;
                break;
            }
            if (block == 0x21)
            {
                int label = r.Byte();
                if (label == 0xF9)
                {
                    int size = r.Byte();
                    if (size != 4) throw new InvalidDataException("Bad graphic control extension.");
                    int flags = r.Byte();
                    control = new GifFrameInfo
                    {
                        Disposal = flags >> 2 & 7,
                        HasTransparency = (flags & 1) != 0,
                        DelayCs = r.UInt16(),
                        TransparentIndex = r.Byte(),
                    };
                    if (r.Byte() != 0) throw new InvalidDataException("Graphic control extension not terminated.");
                }
                else if (label == 0xFF)
                {
                    var sub = r.SubBlock();
                    string app = sub == null ? "" : Encoding.ASCII.GetString(sub);
                    var data = r.SubBlock();
                    if ((app == "NETSCAPE2.0" || app == "ANIMEXTS1.0") && data != null && data.Length >= 3 && data[0] == 1)
                        info.LoopCount = data[1] | data[2] << 8;
                    if (data != null) r.SkipSubBlocks();
                }
                else r.SkipSubBlocks();
                continue;
            }
            if (block != 0x2C) throw new InvalidDataException("Unexpected block 0x" + block.ToString("X2") + ".");
            var frame = control ?? new GifFrameInfo();
            control = null;
            frame.Left = r.UInt16();
            frame.Top = r.UInt16();
            frame.Width = r.UInt16();
            frame.Height = r.UInt16();
            int fp = r.Byte();
            frame.HasLocalColorTable = (fp & 0x80) != 0;
            frame.Interlaced = (fp & 0x40) != 0;
            if (frame.HasLocalColorTable) r.Skip((2 << (fp & 7)) * 3);
            frame.LzwMinCodeSize = r.Byte();
            frame.DataLength = r.SkipSubBlocks();
            info.Frames.Add(frame);
        }
        return info;
    }

    private sealed class Reader
    {
        private readonly Stream _s;

        public Reader(Stream s) => _s = s;

        public int TryByte() => _s.ReadByte();

        public int Byte()
        {
            int b = _s.ReadByte();
            if (b < 0) throw new InvalidDataException("Unexpected end of the GIF data.");
            return b;
        }

        public int UInt16() => Byte() | Byte() << 8;

        public byte[] Bytes(int n)
        {
            var buffer = new byte[n];
            int read = 0;
            while (read < n)
            {
                int got = _s.Read(buffer, read, n - read);
                if (got <= 0) throw new InvalidDataException("Unexpected end of the GIF data.");
                read += got;
            }
            return buffer;
        }

        public void Skip(int n) => Bytes(n);

        /// <summary>One sub-block, or null for the terminator.</summary>
        public byte[]? SubBlock()
        {
            int n = Byte();
            return n == 0 ? null : Bytes(n);
        }

        /// <summary>Skips sub-blocks through the terminator; returns the data length.</summary>
        public int SkipSubBlocks()
        {
            int total = 0;
            int n;
            while ((n = Byte()) != 0)
            {
                Skip(n);
                total += n;
            }
            return total;
        }
    }
}

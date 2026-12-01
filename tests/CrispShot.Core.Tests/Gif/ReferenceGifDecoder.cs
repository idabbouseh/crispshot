using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CrispShot.Tests.Gif;

/// <summary>
/// A complete GIF decoder written for the tests only, independent of the app's encoder and
/// reader: parses every block, LZW-decodes each image, and composites frames onto a canvas
/// following the disposal methods, so tests compare what a viewer would actually show.
/// </summary>
internal sealed class ReferenceGifDecoder
{
    public sealed class Frame
    {
        public int Left, Top, Width, Height, DelayCs, Disposal;
        public bool Transparent;
        public int TransparentIndex;
        /// <summary>The whole canvas after this frame was drawn, 0xRRGGBB per pixel.</summary>
        public int[] Canvas = Array.Empty<int>();
    }

    public string Version = "";
    public int Width, Height;
    public int? LoopCount;
    public bool Trailer;
    public readonly List<Frame> Frames = new List<Frame>();

    public static ReferenceGifDecoder Decode(byte[] data)
    {
        var d = new ReferenceGifDecoder();
        d.Parse(data);
        return d;
    }

    private void Parse(byte[] data)
    {
        int pos = 0;
        int Byte() => pos < data.Length ? data[pos++] : throw new InvalidDataException("Truncated at " + pos);
        int U16() => Byte() | Byte() << 8;

        Version = Encoding.ASCII.GetString(data, 0, 6);
        pos = 6;
        Width = U16();
        Height = U16();
        int packed = Byte();
        int background = Byte();
        Byte();
        int[]? global = null;
        if ((packed & 0x80) != 0) global = ReadTable(data, ref pos, 2 << (packed & 7));

        var canvas = new int[Width * Height];
        int delay = 0, disposal = 0, transIndex = 0;
        bool trans = false;
        while (pos < data.Length)
        {
            int block = Byte();
            if (block == 0x3B)
            {
                Trailer = true;
                return;
            }
            if (block == 0x21)
            {
                int label = Byte();
                if (label == 0xF9)
                {
                    if (Byte() != 4) throw new InvalidDataException("GCE size");
                    int f = Byte();
                    disposal = f >> 2 & 7;
                    trans = (f & 1) != 0;
                    delay = U16();
                    transIndex = Byte();
                    if (Byte() != 0) throw new InvalidDataException("GCE terminator");
                }
                else if (label == 0xFF)
                {
                    int n = Byte();
                    string app = Encoding.ASCII.GetString(data, pos, n);
                    pos += n;
                    while ((n = Byte()) != 0)
                    {
                        if (app == "NETSCAPE2.0" && n == 3 && data[pos] == 1) LoopCount = data[pos + 1] | data[pos + 2] << 8;
                        pos += n;
                    }
                }
                else
                {
                    int n;
                    while ((n = Byte()) != 0) pos += n;
                }
                continue;
            }
            if (block != 0x2C) throw new InvalidDataException("Unknown block " + block + " at " + (pos - 1));
            var frame = new Frame { Left = U16(), Top = U16(), Width = U16(), Height = U16(), DelayCs = delay, Disposal = disposal, Transparent = trans, TransparentIndex = transIndex };
            int fp = Byte();
            int[]? table = global;
            if ((fp & 0x80) != 0) table = ReadTable(data, ref pos, 2 << (fp & 7));
            if ((fp & 0x40) != 0) throw new NotSupportedException("interlaced");
            if (table == null) throw new InvalidDataException("no colour table");
            int minCode = Byte();
            var compressed = new MemoryStream();
            int len;
            while ((len = Byte()) != 0)
            {
                compressed.Write(data, pos, len);
                pos += len;
            }
            var pixels = Lzw(compressed.ToArray(), minCode, frame.Width * frame.Height);
            if (frame.Left + frame.Width > Width || frame.Top + frame.Height > Height) throw new InvalidDataException("frame outside canvas");
            for (int y = 0; y < frame.Height; y++)
            {
                for (int x = 0; x < frame.Width; x++)
                {
                    int idx = pixels[y * frame.Width + x];
                    if (frame.Transparent && idx == frame.TransparentIndex) continue;
                    canvas[(frame.Top + y) * Width + frame.Left + x] = table[idx];
                }
            }
            frame.Canvas = (int[])canvas.Clone();
            Frames.Add(frame);
            if (frame.Disposal == 2)
            {
                for (int y = 0; y < frame.Height; y++)
                    for (int x = 0; x < frame.Width; x++)
                        canvas[(frame.Top + y) * Width + frame.Left + x] = table[background];
            }
            delay = 0;
            disposal = 0;
            trans = false;
        }
        throw new InvalidDataException("No trailer");
    }

    private static int[] ReadTable(byte[] data, ref int pos, int entries)
    {
        var table = new int[entries];
        for (int i = 0; i < entries; i++, pos += 3) table[i] = data[pos] << 16 | data[pos + 1] << 8 | data[pos + 2];
        return table;
    }

    /// <summary>Textbook GIF LZW decoding: the dictionary grows by one entry per code after the
    /// first, and the code width grows when the dictionary size reaches the next power of two.</summary>
    private static byte[] Lzw(byte[] input, int minCodeSize, int pixelCount)
    {
        int clear = 1 << minCodeSize, end = clear + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var length = new int[4096];
        for (int i = 0; i < clear; i++)
        {
            prefix[i] = -1;
            suffix[i] = (byte)i;
            length[i] = 1;
        }
        var output = new List<byte>(pixelCount);
        int codeSize = minCodeSize + 1, avail = clear + 2, old = -1;
        long bits = 0;
        int bitCount = 0, pos = 0;
        bool sawEnd = false;
        var stack = new byte[4096];
        while (true)
        {
            while (bitCount < codeSize && pos < input.Length)
            {
                bits |= (long)input[pos++] << bitCount;
                bitCount += 8;
            }
            if (bitCount < codeSize) break;
            int code = (int)(bits & ((1 << codeSize) - 1));
            bits >>= codeSize;
            bitCount -= codeSize;
            if (code == clear)
            {
                codeSize = minCodeSize + 1;
                avail = clear + 2;
                old = -1;
                continue;
            }
            if (code == end)
            {
                sawEnd = true;
                break;
            }
            if (old == -1)
            {
                if (code >= clear) throw new InvalidDataException("first code after clear is not a literal");
                output.Add((byte)code);
                old = code;
                continue;
            }
            int inCode = code;
            byte first;
            if (code < avail)
            {
                first = FirstByte(code, prefix, suffix);
            }
            else if (code == avail)
            {
                first = FirstByte(old, prefix, suffix);
            }
            else throw new InvalidDataException("code " + code + " beyond table " + avail);
            if (avail < 4096)
            {
                prefix[avail] = old;
                suffix[avail] = first;
                length[avail] = length[old] + 1;
                avail++;
                if (avail == 1 << codeSize && codeSize < 12) codeSize++;
            }
            int c = inCode, sp = 0;
            while (c >= 0)
            {
                stack[sp++] = suffix[c];
                c = c < clear ? -1 : prefix[c];
            }
            while (sp > 0) output.Add(stack[--sp]);
            old = inCode;
        }
        if (!sawEnd) throw new InvalidDataException("no end code");
        if (output.Count != pixelCount) throw new InvalidDataException("decoded " + output.Count + " pixels, expected " + pixelCount);
        return output.ToArray();
    }

    private static byte FirstByte(int code, int[] prefix, byte[] suffix)
    {
        while (prefix[code] >= 0) code = prefix[code];
        return suffix[code];
    }
}

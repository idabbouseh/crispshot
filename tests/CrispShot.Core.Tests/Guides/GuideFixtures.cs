using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;

namespace CrispShot.Tests.Guides;

/// <summary>Sample guides and real (tiny) PNG files for the package and exporter tests.</summary>
internal static class GuideFixtures
{
    public static readonly DateTime Created = new DateTime(2026, 3, 14, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>A valid RGB PNG with a simple gradient, built with DeflateStream so it works on
    /// net48 as well as net10.0.</summary>
    public static byte[] Png(int width, int height)
    {
        var raw = new byte[(width * 3 + 1) * height];
        int i = 0;
        for (int y = 0; y < height; y++)
        {
            raw[i++] = 0;
            for (int x = 0; x < width; x++)
            {
                raw[i++] = (byte)(x * 255 / Math.Max(1, width - 1));
                raw[i++] = (byte)(y * 255 / Math.Max(1, height - 1));
                raw[i++] = 128;
            }
        }
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var ihdr = new byte[13];
        BigEndian(ihdr, 0, (uint)width);
        BigEndian(ihdr, 4, (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", Zlib(raw));
        Chunk(ms, "IEND", new byte[0]);
        return ms.ToArray();
    }

    private static byte[] Zlib(byte[] data)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0x78);
        ms.WriteByte(0x9C);
        using (var d = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) d.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (byte x in data)
        {
            a = (a + x) % 65521;
            b = (b + a) % 65521;
        }
        var tail = new byte[4];
        BigEndian(tail, 0, (b << 16) | a);
        ms.Write(tail, 0, 4);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var head = new byte[8];
        BigEndian(head, 0, (uint)data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head, 0, 8);
        s.Write(data, 0, data.Length);
        uint crc = 0xFFFFFFFF;
        for (int i = 4; i < 8; i++) crc = Crc(crc, head[i]);
        foreach (byte x in data) crc = Crc(crc, x);
        var tail = new byte[4];
        BigEndian(tail, 0, crc ^ 0xFFFFFFFF);
        s.Write(tail, 0, 4);
    }

    private static uint Crc(uint crc, byte b)
    {
        crc ^= b;
        for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        return crc;
    }

    private static void BigEndian(byte[] buf, int offset, uint v)
    {
        buf[offset] = (byte)(v >> 24);
        buf[offset + 1] = (byte)(v >> 16);
        buf[offset + 2] = (byte)(v >> 8);
        buf[offset + 3] = (byte)v;
    }

    public sealed class Images : IStepImages
    {
        public Dictionary<string, byte[]> Png { get; } = new Dictionary<string, byte[]>();
        public byte[]? GetFlattenedPng(string stepId) => Png.TryGetValue(stepId, out var b) ? b : null;
    }

    /// <summary>A guide with a wide step, a note, a tall step and a step with a description,
    /// plus matching content and flattened images.</summary>
    public static (Guide Guide, MemoryStepContent Content, Images Images) Sample(GuideMode mode)
    {
        var guide = new Guide
        {
            Title = "Create an invoice & send it <fast>",
            Mode = mode,
            Created = Created,
            Tester = "Dana \u00D6'Brien",
            Environment = "Windows 11, SAP GUI 8.0",
            TestCase = "TC-42",
            AlwaysHide = new List<string> { "Acme Corp" },
        };
        var content = new MemoryStepContent();
        var images = new Images();
        void Add(GuideStep s, int w, int h)
        {
            guide.Steps.Add(s);
            if (s.IsNote) return;
            var png = Png(w, h);
            content.SetPng(s.Id, png);
            content.SetAnnotationsJson(s.Id, "{\"version\":1,\"width\":" + w + ",\"height\":" + h + ",\"annotations\":[]}");
            images.Png[s.Id] = png;
        }
        Add(new GuideStep
        {
            Id = "s1", Title = "Click **New invoice**.", Time = Created.AddMinutes(1), ImageWidth = 1600, ImageHeight = 400,
            Click = new PointI(120, 80), Expected = "The form opens", Actual = "The form opened", Status = StepStatus.Pass,
        }, 1600, 400);
        Add(new GuideStep { Id = "n1", IsNote = true, Title = "Before you continue", Description = "Check the **customer** number.\nIt is on the order.", Time = Created.AddMinutes(2) }, 0, 0);
        Add(new GuideStep
        {
            Id = "s2", Title = "Select the **Express** check box.", Time = Created.AddMinutes(3), ImageWidth = 300, ImageHeight = 900,
            Status = StepStatus.Fail, Actual = "Nothing happened", Comment = "See ticket 7",
        }, 300, 900);
        Add(new GuideStep
        {
            Id = "s3", Title = "", Description = "Type the amount, then press Enter. Unicode: \u00E9\u4E2D\U0001F600", Time = Created.AddMinutes(4),
            ImageWidth = 64, ImageHeight = 48, Status = StepStatus.Blocked,
        }, 64, 48);
        return (guide, content, images);
    }
}

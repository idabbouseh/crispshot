using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Imaging;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace CrispShot.Platform;

/// <summary>Conversions between <see cref="PixelBuffer"/>, WPF bitmaps, GDI+ bitmaps and image
/// files. Everything here is safe on background threads (results are frozen).</summary>
public static class ImageCodec
{
    public static BitmapSource ToBitmapSource(PixelBuffer image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        var bmp = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Data, image.Stride);
        bmp.Freeze();
        return bmp;
    }

    public static PixelBuffer FromBitmapSource(BitmapSource source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        BitmapSource bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var buffer = new PixelBuffer(bgra.PixelWidth, bgra.PixelHeight);
        bgra.CopyPixels(Int32Rect.Empty, buffer.Data, buffer.Stride, 0);
        return buffer;
    }

    /// <summary>A GDI+ bitmap copy. Use <see cref="DrawingImaging.PixelFormat.Format32bppRgb"/> for
    /// the clipboard so apps that ignore alpha never paste a black background.</summary>
    public static Drawing.Bitmap ToBitmap(PixelBuffer image, DrawingImaging.PixelFormat format = DrawingImaging.PixelFormat.Format32bppArgb)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        if (format != DrawingImaging.PixelFormat.Format32bppArgb && format != DrawingImaging.PixelFormat.Format32bppRgb)
            throw new ArgumentException("Only 32-bit formats are supported.", nameof(format));
        var bitmap = new Drawing.Bitmap(image.Width, image.Height, format);
        var data = bitmap.LockBits(new Drawing.Rectangle(0, 0, image.Width, image.Height), DrawingImaging.ImageLockMode.WriteOnly, format);
        try
        {
            CopyRows(image.Data, image.Stride, data.Scan0, data.Stride, image.Height, toNative: true);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }

    public static PixelBuffer FromBitmap(Drawing.Bitmap bitmap)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
        var buffer = new PixelBuffer(bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(new Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height), DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppArgb);
        try
        {
            CopyRows(buffer.Data, buffer.Stride, data.Scan0, data.Stride, buffer.Height, toNative: false);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return buffer;
    }

    public static byte[] EncodePng(PixelBuffer image)
    {
        using var ms = new MemoryStream();
        WritePng(image, ms);
        return ms.ToArray();
    }

    public static void WritePng(PixelBuffer image, Stream stream)
    {
        var encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource(image)));
        encoder.Save(stream);
    }

    public static void SavePng(PixelBuffer image, string path) => SaveAtomically(path, s => WritePng(image, s));

    /// <summary>JPEG has no alpha: the image is flattened to 24-bit first.</summary>
    public static void SaveJpeg(PixelBuffer image, string path, int quality = 90)
    {
        SaveAtomically(path, s =>
        {
            var rgb = new FormatConvertedBitmap(ToBitmapSource(image), PixelFormats.Bgr24, null, 0);
            var encoder = new JpegBitmapEncoder { QualityLevel = Math.Max(1, Math.Min(100, quality)) };
            encoder.Frames.Add(BitmapFrame.Create(rgb));
            encoder.Save(s);
        });
    }

    /// <summary>Saves by extension: ".jpg"/".jpeg" as JPEG, anything else as PNG.</summary>
    public static void Save(PixelBuffer image, string path, int jpegQuality = 90)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".jpg" || ext == ".jpeg") SaveJpeg(image, path, jpegQuality);
        else SavePng(image, path);
    }

    /// <summary>Loads PNG, JPG, BMP, TIFF, ICO, or the first frame of a GIF.</summary>
    public static PixelBuffer Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Load(stream);
    }

    public static PixelBuffer Load(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("The image has no frames.");
        return FromBitmapSource(decoder.Frames[0]);
    }

    public static bool IsSupportedImageFile(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".png": case ".jpg": case ".jpeg": case ".bmp": case ".gif": case ".tif": case ".tiff": case ".ico":
                return true;
            default:
                return false;
        }
    }

    // Writes next to the target and renames, so a crash or full disk never leaves a half-written image.
    private static void SaveAtomically(string path, Action<Stream> write)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(fs);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            throw;
        }
    }

    private static unsafe void CopyRows(byte[] managed, int managedStride, IntPtr native, int nativeStride, int rows, bool toNative)
    {
        int rowBytes = Math.Min(managedStride, Math.Abs(nativeStride));
        fixed (byte* m = managed)
        {
            for (int y = 0; y < rows; y++)
            {
                byte* n = (byte*)native + (long)y * nativeStride;
                byte* mm = m + (long)y * managedStride;
                if (toNative) Buffer.MemoryCopy(mm, n, rowBytes, rowBytes);
                else Buffer.MemoryCopy(n, mm, rowBytes, rowBytes);
            }
        }
    }
}

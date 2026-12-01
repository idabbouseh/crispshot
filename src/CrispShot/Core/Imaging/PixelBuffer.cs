using System;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Imaging;

/// <summary>
/// A 32-bit BGRA image held in managed memory: 8 bits per channel, rows top-down,
/// Stride = Width * 4. Screen captures always have alpha 255. Colours passed to and returned by
/// the pixel accessors are 0xAARRGGBB.
/// </summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
        Width = width;
        Height = height;
        Data = new byte[checked(width * height * 4)];
    }

    public PixelBuffer(int width, int height, byte[] data)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (data.Length != checked(width * height * 4)) throw new ArgumentException("Data length must be width * height * 4.", nameof(data));
        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }
    public int Stride => Width * 4;
    public SizeI Size => new SizeI(Width, Height);
    public RectI Bounds => new RectI(0, 0, Width, Height);

    public uint GetPixel(int x, int y)
    {
        CheckPoint(x, y);
        int i = (y * Width + x) * 4;
        return (uint)(Data[i] | Data[i + 1] << 8 | Data[i + 2] << 16 | Data[i + 3] << 24);
    }

    public void SetPixel(int x, int y, uint argb)
    {
        CheckPoint(x, y);
        int i = (y * Width + x) * 4;
        Data[i] = (byte)argb;
        Data[i + 1] = (byte)(argb >> 8);
        Data[i + 2] = (byte)(argb >> 16);
        Data[i + 3] = (byte)(argb >> 24);
    }

    public void Fill(uint argb) => Fill(Bounds, argb);

    /// <summary>Fills the part of the rectangle that lies inside the image.</summary>
    public void Fill(RectI rect, uint argb)
    {
        var r = rect.Intersect(Bounds);
        if (r.IsEmpty) return;
        var row = new byte[r.Width * 4];
        for (int i = 0; i < row.Length; i += 4)
        {
            row[i] = (byte)argb;
            row[i + 1] = (byte)(argb >> 8);
            row[i + 2] = (byte)(argb >> 16);
            row[i + 3] = (byte)(argb >> 24);
        }
        for (int y = r.Top; y < r.Bottom; y++)
            Buffer.BlockCopy(row, 0, Data, (y * Width + r.X) * 4, row.Length);
    }

    /// <summary>A copy of the part of the rectangle inside the image. Throws when that part is empty.</summary>
    public PixelBuffer Crop(RectI rect)
    {
        var r = rect.Intersect(Bounds);
        if (r.IsEmpty) throw new ArgumentException("The crop rectangle does not overlap the image.", nameof(rect));
        var result = new PixelBuffer(r.Width, r.Height);
        int rowBytes = r.Width * 4;
        for (int y = 0; y < r.Height; y++)
            Buffer.BlockCopy(Data, ((r.Y + y) * Width + r.X) * 4, result.Data, y * rowBytes, rowBytes);
        return result;
    }

    public PixelBuffer Clone() => new PixelBuffer(Width, Height, (byte[])Data.Clone());

    /// <summary>Copies this image into <paramref name="destination"/> with its top-left corner at
    /// <paramref name="at"/>, clipped to the destination.</summary>
    public void CopyTo(PixelBuffer destination, PointI at)
    {
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        var target = new RectI(at.X, at.Y, Width, Height).Intersect(destination.Bounds);
        if (target.IsEmpty) return;
        int srcX = target.X - at.X;
        int srcY = target.Y - at.Y;
        int rowBytes = target.Width * 4;
        for (int y = 0; y < target.Height; y++)
        {
            Buffer.BlockCopy(Data, ((srcY + y) * Width + srcX) * 4,
                destination.Data, ((target.Y + y) * destination.Width + target.X) * 4, rowBytes);
        }
    }

    private void CheckPoint(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(x), "Pixel " + x + "," + y + " is outside the image.");
    }
}

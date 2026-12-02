using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CrispShot.Core.Imaging;
using WinForms = System.Windows.Forms;

namespace CrispShot.Platform;

/// <summary>Clipboard access. Must be called on an STA thread (the UI thread). Never logs
/// clipboard contents, only sizes and timings.</summary>
public static class ClipboardService
{
    private const int Retries = 10;
    private const int RetryDelayMs = 50;

    /// <summary>Puts the image on the clipboard as a 32 bpp device-independent bitmap with opaque
    /// pixels (so nothing pastes with a black background; Windows synthesises CF_BITMAP from it) plus
    /// a "PNG" stream for apps that prefer it.</summary>
    public static void SetImage(PixelBuffer image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        var sw = Stopwatch.StartNew();
        // PNG encoding is the slow part; it runs on a worker thread while the DIB is built here.
        // Both only read the pixels, and the method waits for both before returning.
        var pngTask = Task.Run(() => ImageCodec.EncodePng(image));
        byte[] dib = Dib.Encode(image);
        long dibMs = sw.ElapsedMilliseconds;
        byte[] pngBytes = pngTask.GetAwaiter().GetResult();
        long pngMs = sw.ElapsedMilliseconds;
        using var dibStream = new MemoryStream(dib, writable: false);
        using var png = new MemoryStream(pngBytes, writable: false);
        var data = new WinForms.DataObject();
        data.SetData(WinForms.DataFormats.Dib, false, dibStream);
        data.SetData("PNG", false, png);
        // copy: true flushes the data into the clipboard, so it survives our objects being disposed
        // and the app exiting.
        WinForms.Clipboard.SetDataObject(data, true, Retries, RetryDelayMs);
        long total = sw.ElapsedMilliseconds;
        LastImageTiming = $"DIB built in {dibMs} ms, PNG ({pngBytes.Length / 1024} KB, encoded in parallel) ready at {pngMs} ms, clipboard call {total - pngMs} ms, total {total} ms";
        Log.Info("Copied image " + image.Width + "x" + image.Height + " to the clipboard in " + total + " ms.");
    }

    /// <summary>Where the last <see cref="SetImage"/> spent its time (for the self-test report).</summary>
    internal static string LastImageTiming { get; private set; } = "";

    public static void SetText(string text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        var data = new WinForms.DataObject();
        data.SetData(WinForms.DataFormats.UnicodeText, true, text);
        WinForms.Clipboard.SetDataObject(data, true, Retries, RetryDelayMs);
    }

    /// <summary>Puts rich text (pasted with formatting and pictures into Word or Outlook) plus a
    /// plain-text version for other apps.</summary>
    public static void SetRtf(string rtf, string plainText)
    {
        if (rtf == null) throw new ArgumentNullException(nameof(rtf));
        var data = new WinForms.DataObject();
        data.SetData(WinForms.DataFormats.Rtf, false, rtf);
        data.SetData(WinForms.DataFormats.UnicodeText, true, plainText ?? "");
        WinForms.Clipboard.SetDataObject(data, true, Retries, RetryDelayMs);
        Log.Info("Copied rich text (" + rtf.Length / 1024 + " KB) to the clipboard.");
    }

    /// <summary>The clipboard's rich text, or null (self-test).</summary>
    public static string? GetRtf() => Retry(() => WinForms.Clipboard.ContainsText(WinForms.TextDataFormat.Rtf) ? WinForms.Clipboard.GetText(WinForms.TextDataFormat.Rtf) : null);

    /// <summary>Puts files on the clipboard as a file drop (paste into Explorer, Teams, Outlook).</summary>
    public static void SetFiles(IEnumerable<string> paths)
    {
        var list = new StringCollection();
        foreach (var p in paths) list.Add(Path.GetFullPath(p));
        if (list.Count == 0) throw new ArgumentException("No files given.", nameof(paths));
        var data = new WinForms.DataObject();
        data.SetFileDropList(list);
        WinForms.Clipboard.SetDataObject(data, true, Retries, RetryDelayMs);
    }

    public static string? GetText() => Retry(() => WinForms.Clipboard.ContainsText() ? WinForms.Clipboard.GetText() : null);

    /// <summary>The clipboard image: a "PNG" stream, a bitmap, or a single dropped image file.
    /// Null when the clipboard holds no image.</summary>
    public static PixelBuffer? GetImage()
    {
        return Retry(() =>
        {
            var data = WinForms.Clipboard.GetDataObject();
            if (data == null) return null;
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png)
            {
                try
                {
                    return ImageCodec.Load(png);
                }
                catch (Exception ex) when (ex is NotSupportedException || ex is FileFormatException || ex is InvalidDataException)
                {
                    Log.Warn("Clipboard PNG could not be decoded; trying the bitmap.", ex);
                }
            }
            if (WinForms.Clipboard.ContainsImage())
            {
                using var image = WinForms.Clipboard.GetImage();
                if (image != null)
                {
                    using var bitmap = new System.Drawing.Bitmap(image);
                    var buffer = ImageCodec.FromBitmap(bitmap);
                    // CF_BITMAP has no meaningful alpha.
                    ImageOps.MakeOpaque(buffer);
                    return buffer;
                }
            }
            if (WinForms.Clipboard.ContainsFileDropList())
            {
                var files = WinForms.Clipboard.GetFileDropList().Cast<string>().ToList();
                if (files.Count == 1 && ImageCodec.IsSupportedImageFile(files[0]) && File.Exists(files[0]))
                    return ImageCodec.Load(files[0]);
            }
            return null;
        });
    }

    public static IReadOnlyList<string> GetFiles() =>
        Retry(() => WinForms.Clipboard.ContainsFileDropList() ? WinForms.Clipboard.GetFileDropList().Cast<string>().ToList() : new List<string>())
        ?? new List<string>();

    // Another app can hold the clipboard open for a moment; reads are retried like SetDataObject does.
    private static T? Retry<T>(Func<T?> read) where T : class
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return read();
            }
            catch (ExternalException ex) when (attempt < Retries)
            {
                if (attempt == 0) Log.Warn("Clipboard busy (0x" + ex.ErrorCode.ToString("X8") + "), retrying.");
                Thread.Sleep(RetryDelayMs);
            }
        }
    }
}

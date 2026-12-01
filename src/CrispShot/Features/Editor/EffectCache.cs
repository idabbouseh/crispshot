using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Platform;

namespace CrispShot.Features.Editor;

/// <summary>A computed effect, ready to draw: the patch and its frozen bitmap.</summary>
internal sealed class EffectBitmap
{
    public EffectBitmap(EffectPatch patch, BitmapSource bitmap)
    {
        Patch = patch;
        Bitmap = bitmap;
    }

    public EffectPatch Patch { get; }
    public BitmapSource Bitmap { get; }
}

/// <summary>
/// Pixel effects (redaction, highlight) for one editor, computed in Core from the base image and
/// cached by their inputs. Small areas are computed on the spot; large ones on a background task,
/// debounced while the user drags, with a neutral placeholder drawn until they arrive (never the
/// unredacted pixels). Export asks for <see cref="ComputeNow"/> so it never waits on a placeholder.
/// </summary>
internal sealed class EffectCache : IDisposable
{
    // Up to this many work pixels an effect is computed synchronously on the UI thread (a few ms).
    private const long SyncPixelLimit = 400_000;
    private const int MaxEntries = 48;

    private readonly PixelBuffer _image;
    private readonly Dictionary<string, EffectBitmap?> _cache = new Dictionary<string, EffectBitmap?>(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new LinkedList<string>();
    private readonly Dictionary<int, Annotation> _pending = new Dictionary<int, Annotation>();
    private readonly HashSet<int> _running = new HashSet<int>();
    private readonly DispatcherTimer _timer;
    private bool _disposed;

    public EffectCache(PixelBuffer image, Dispatcher dispatcher)
    {
        _image = image ?? throw new ArgumentNullException(nameof(image));
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(70), DispatcherPriority.Background, (_, _) => StartPending(), dispatcher);
    }

    /// <summary>Raised on the UI thread when a background computation finished.</summary>
    public event EventHandler? PatchReady;

    public static bool HasEffect(Annotation a) => a is HighlightAnnotation || (a is RedactAnnotation r && r.Mode != RedactMode.Solid);

    /// <summary>The integer image area an effect covers (rounded edges, clipped to the image).</summary>
    public static RectI AreaOf(BoxAnnotation a, SizeI imageSize) =>
        a.Rect.ToRoundedRectI().Intersect(new RectI(0, 0, imageSize.Width, imageSize.Height));

    /// <summary>The cached effect, computing it now when it is small. Returns null (draw a
    /// placeholder) while a large one is computed in the background. <paramref name="slot"/>
    /// identifies the annotation being drawn so only its latest request is computed.</summary>
    public EffectBitmap? Get(BoxAnnotation a, int slot)
    {
        if (_disposed) return null;
        var area = AreaOf(a, _image.Size);
        if (area.IsEmpty) return null;
        string key = Key(a, area);
        if (_cache.TryGetValue(key, out var hit)) return hit;
        if (WorkPixels(a, area) <= SyncPixelLimit) return Store(key, Compute(_image, a, area));
        _pending[slot] = a.Clone();
        _timer.Stop();
        _timer.Start();
        return null;
    }

    /// <summary>Computes the effect synchronously (export).</summary>
    public EffectBitmap? ComputeNow(BoxAnnotation a)
    {
        var area = AreaOf(a, _image.Size);
        if (area.IsEmpty) return null;
        string key = Key(a, area);
        if (_cache.TryGetValue(key, out var hit)) return hit;
        return Store(key, Compute(_image, a, area));
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _pending.Clear();
        _cache.Clear();
        _order.Clear();
    }

    private void StartPending()
    {
        _timer.Stop();
        if (_disposed) return;
        foreach (var slot in new List<int>(_pending.Keys))
        {
            if (_running.Contains(slot)) continue;
            var a = (BoxAnnotation)_pending[slot];
            _pending.Remove(slot);
            _running.Add(slot);
            var area = AreaOf(a, _image.Size);
            string key = Key(a, area);
            var image = _image;
            var dispatcher = _timer.Dispatcher;
            Task.Run(() => Compute(image, a, area)).ContinueWith(t =>
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    _running.Remove(slot);
                    if (_disposed) return;
                    if (t.Exception != null) Log.Warn("Computing an editor effect failed.", t.Exception.GetBaseException());
                    else Store(key, t.Result);
                    if (_pending.Count > 0) StartPending();
                    PatchReady?.Invoke(this, EventArgs.Empty);
                }));
            }, TaskScheduler.Default);
        }
    }

    private EffectBitmap? Store(string key, EffectBitmap? value)
    {
        if (!_cache.ContainsKey(key)) _order.AddLast(key);
        _cache[key] = value;
        while (_order.Count > MaxEntries)
        {
            _cache.Remove(_order.First!.Value);
            _order.RemoveFirst();
        }
        return value;
    }

    private static EffectBitmap? Compute(PixelBuffer image, BoxAnnotation a, RectI area)
    {
        EffectPatch? patch = a switch
        {
            HighlightAnnotation h => PixelEffects.Multiply(image, area, h.Color),
            RedactAnnotation { Mode: RedactMode.Blur } r => PixelEffects.Blur(image, area, AnnotationMetrics.BlurRadius(r.Size)),
            RedactAnnotation r => PixelEffects.Pixelate(image, area, AnnotationMetrics.PixelateBlock(r.Size)),
            _ => null,
        };
        return patch == null ? null : new EffectBitmap(patch, ImageCodec.ToBitmapSource(patch.Pixels));
    }

    private static long WorkPixels(BoxAnnotation a, RectI area)
    {
        if (a is RedactAnnotation { Mode: RedactMode.Blur } r)
        {
            int m = AnnotationMetrics.BlurRadius(r.Size) * PixelEffects.BlurPasses;
            return area.Inflate(m, m).Area;
        }
        return area.Area;
    }

    private static string Key(BoxAnnotation a, RectI area)
    {
        int mode = a is RedactAnnotation r ? (int)r.Mode : -1;
        return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
            a.Kind, area.X, area.Y, area.Width, area.Height, a.Color, a.Size, mode);
    }
}

using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;

namespace CrispShot.Core.Stitching;

public enum StitchStatus
{
    /// <summary>The first frame was stored.</summary>
    First,
    /// <summary>New rows were appended.</summary>
    Appended,
    /// <summary>The content did not move: the end of the page (or the page ignores the input).</summary>
    NoMovement,
    /// <summary>The frame did not line up with the previous one; it was not used.</summary>
    AlignmentFailed,
    /// <summary>The result reached the maximum height; rows past it were dropped.</summary>
    HeightLimit,
}

/// <summary>What happened to one frame passed to <see cref="ScrollStitcher.Add"/>.</summary>
public readonly struct StitchStep
{
    public StitchStep(StitchStatus status, Alignment alignment, int appendedRows)
    {
        Status = status;
        Alignment = alignment;
        AppendedRows = appendedRows;
    }

    public StitchStatus Status { get; }
    public Alignment Alignment { get; }
    public int AppendedRows { get; }

    /// <summary>True when the capture loop should stop.</summary>
    public bool IsFinal => Status == StitchStatus.NoMovement || Status == StitchStatus.AlignmentFailed || Status == StitchStatus.HeightLimit;
}

/// <summary>
/// Builds one tall image from frames of a scrolling region (PLAN 5.7). Pure and incremental: each
/// frame is hashed once, aligned with the previous one and only its new rows are copied.
/// The result is: the first frame down to the bottom band, the new rows of every later frame,
/// then the bottom band (sticky footer) of the last frame. Static top and bottom bands are
/// detected on the first pair that moved and then kept once. Where two frames disagree about an
/// overlapping row (a hover highlight under the parked cursor), the copy farther from
/// <see cref="StitchOptions.NoiseRow"/> wins. A strip at the right edge that moves on its own (a
/// scroll bar) is cropped.
/// </summary>
public sealed class ScrollStitcher
{
    private readonly StitchOptions _options;
    private readonly List<int> _steps = new List<int>();
    private PixelBuffer? _first;
    private PixelBuffer? _last;
    private ulong[]? _lastHashes;
    private RowBuffer? _rows;
    private StaticBands _bands;
    private int _lastBase;
    private bool _stopped;
    private int[] _stripMismatch = new int[0];
    private int _stripCompared;

    public ScrollStitcher(StitchOptions? options = null) => _options = options ?? new StitchOptions();

    public int FrameWidth => _first?.Width ?? 0;
    public int FrameHeight => _first?.Height ?? 0;
    /// <summary>Frames that contributed rows (the first one included).</summary>
    public int FramesUsed { get; private set; }
    /// <summary>The offsets of every appended frame, in order.</summary>
    public IReadOnlyList<int> Steps => _steps;
    public StaticBands Bands => _bands;
    /// <summary>Height the result has right now.</summary>
    public int Height => _rows == null ? FrameHeight : _rows.Height + _bands.Bottom;

    /// <summary>Adds the next frame. <paramref name="expectedStep"/> is how far the caller expects
    /// the content moved (from the scroll it sent); 0 means "about as far as last time". It only
    /// breaks ties between offsets that fit equally well (repeated content).</summary>
    public StitchStep Add(PixelBuffer frame, int expectedStep = 0)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (_first == null)
        {
            _first = frame;
            _last = frame;
            _lastHashes = Hash(frame);
            _stripMismatch = new int[StripWidth(frame.Width)];
            FramesUsed = 1;
            return new StitchStep(StitchStatus.First, default, frame.Height);
        }
        if (frame.Width != _first.Width || frame.Height != _first.Height)
            throw new ArgumentException("Every frame must have the size of the first one.", nameof(frame));
        if (_stopped) return new StitchStep(StitchStatus.HeightLimit, default, 0);

        var prev = _last!;
        var prevHashes = _lastHashes!;
        var hashes = Hash(frame);
        int h = frame.Height;
        Alignment alignment;
        if (_rows == null)
        {
            if (RowHasher.SameRows(prevHashes, hashes)) return new StitchStep(StitchStatus.NoMovement, new Alignment(AlignStatus.NoMovement, 0, 1, 0), 0);
            var raw = FrameAligner.DetectRawBands(prevHashes, hashes);
            // Mostly identical frames leave too little to align on; search the whole frame then.
            bool usable = h - raw.Top - raw.Bottom >= h / 4;
            alignment = usable
                ? FrameAligner.FindOffset(prevHashes, hashes, raw.Top, h - raw.Bottom, expectedStep, _options, NoiseFrom(h), NoiseTo(h))
                : FrameAligner.FindOffset(prevHashes, hashes, 0, h, expectedStep, _options, NoiseFrom(h), NoiseTo(h));
            if (alignment.Status != AlignStatus.Aligned) return Final(alignment);
            var bands = FrameAligner.TrimBands(prevHashes, hashes, raw, alignment.Offset);
            if (h - bands.Top - bands.Bottom < alignment.Offset + _options.MinOverlapRows) bands = new StaticBands(0, 0);
            _bands = bands;
            _rows = new RowBuffer(frame.Width);
            _rows.Append(prev, 0, h - bands.Bottom);
            _lastBase = 0;
        }
        else
        {
            int expected = expectedStep > 0 ? expectedStep : (_steps.Count > 0 ? _steps[_steps.Count - 1] : 0);
            alignment = FrameAligner.FindOffset(prevHashes, hashes, _bands.Top, h - _bands.Bottom, expected, _options, NoiseFrom(h), NoiseTo(h));
            if (alignment.Status != AlignStatus.Aligned) return Final(alignment);
        }

        int d = alignment.Offset;
        int maxHeight = Math.Max(_options.MaxHeightPx, h);
        int room = maxHeight - (_rows.Height + _bands.Bottom);
        int take = Math.Max(0, Math.Min(d, room));
        PatchOverlap(prev, prevHashes, frame, hashes, d);
        _rows.Append(frame, h - _bands.Bottom - d, take);
        _lastBase += d;
        _last = frame;
        _lastHashes = hashes;
        _steps.Add(d);
        FramesUsed++;
        if (take < d)
        {
            _stopped = true;
            return new StitchStep(StitchStatus.HeightLimit, alignment, take);
        }
        return new StitchStep(StitchStatus.Appended, alignment, take);
    }

    /// <summary>
    /// Columns cropped from the right because they hold a scroll bar (0 when none was seen): the
    /// strip columns that disagreed with the content on rows where the content agreed, provided
    /// they reach the right edge (scroll bars hug it; a static badge further in does not count).
    /// Content that merely sits in the strip moves with the page and is never cropped.
    /// </summary>
    public int CroppedColumns
    {
        get
        {
            int strip = _stripMismatch.Length;
            if (strip == 0 || _stripCompared == 0) return 0;
            int first = -1, last = -1;
            for (int c = 0; c < strip; c++)
            {
                int n = _stripMismatch[c];
                if (n < 3 || n <= _stripCompared * 0.02) continue;
                if (first < 0) first = c;
                last = c;
            }
            return first >= 0 && last >= strip - 4 ? strip - first : 0;
        }
    }

    /// <summary>The stitched image so far (header, content, footer of the last frame).</summary>
    public PixelBuffer Compose()
    {
        if (_first == null) throw new InvalidOperationException("No frame was added.");
        int width = _first.Width - CroppedColumns;
        if (_rows == null) return width == _first.Width ? _first.Clone() : _first.Crop(new RectI(0, 0, width, _first.Height));
        var last = _last!;
        return _rows.ToPixelBuffer(width, last, last.Height - _bands.Bottom, _bands.Bottom);
    }

    private StitchStep Final(Alignment alignment) =>
        new StitchStep(alignment.Status == AlignStatus.NoMovement ? StitchStatus.NoMovement : StitchStatus.AlignmentFailed, alignment, 0);

    private int NoiseCentre(int height) => _options.NoiseRow >= 0 ? _options.NoiseRow : height / 2;

    private int NoiseHalf(int height) => Math.Max(0, Math.Min(_options.NoiseHalfHeight, height / 16));

    private int NoiseFrom(int height) => NoiseCentre(height) - NoiseHalf(height);

    private int NoiseTo(int height) => NoiseCentre(height) + NoiseHalf(height);

    private ulong[] Hash(PixelBuffer frame) => RowHasher.HashRows(frame, StripWidth(frame.Width));

    private int StripWidth(int width) => Math.Max(0, Math.Min(_options.ScrollbarStripPx, width / 4));

    // Overlapping rows: keep the copy farther from the cursor where the frames disagree, and count
    // how often the right strip disagrees on rows whose content agrees (a scroll bar does).
    private void PatchOverlap(PixelBuffer prev, ulong[] prevHashes, PixelBuffer cur, ulong[] curHashes, int d)
    {
        int h = cur.Height;
        int noise = NoiseCentre(h);
        int strip = _stripMismatch.Length;
        int stripStart = (cur.Width - strip) * 4;
        int stride = cur.Stride;
        for (int y = _bands.Top, end = h - _bands.Bottom - d; y < end; y++)
        {
            if (curHashes[y] != prevHashes[y + d])
            {
                if (Math.Abs(y - noise) > Math.Abs(y + d - noise)) _rows!.SetRow(_lastBase + d + y, cur, y);
                continue;
            }
            if (strip == 0) continue;
            _stripCompared++;
            int a = y * stride + stripStart, b = (y + d) * stride + stripStart;
            for (int c = 0; c < strip; c++, a += 4, b += 4)
            {
                if (cur.Data[a] != prev.Data[b] || cur.Data[a + 1] != prev.Data[b + 1] || cur.Data[a + 2] != prev.Data[b + 2])
                    _stripMismatch[c]++;
            }
        }
    }
}

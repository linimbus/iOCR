// iOCR - built-in OCR engine based on RapidOCR (PaddleOCR PP-OCRv6 small / PP-OCRv5 mobile ONNX models).
// Runs detection, text-line orientation classification and recognition with Microsoft ONNX Runtime.
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace iOCR.App;

/// <summary>RapidOCR pipeline shared by the image editor, batch OCR and the headless CLI.</summary>
internal static class RapidOcr
{
    public const string AutoLanguageTag = OcrLanguageService.AutoLanguageTag;

    private const string ClsModelFile = "ch_ppocr_mobile_v2.0_cls_mobile.onnx";
    private const string ModelFolderName = "ocr";

    private sealed record ModelFiles(string Det, string Rec, string Dict);

    private static readonly ModelFiles SmallModelFiles = new(
        "PP-OCRv6_det_small.onnx",
        "PP-OCRv6_rec_small.onnx",
        "ppocrv6_dict.txt");

    private static readonly ModelFiles MobileModelFiles = new(
        "ch_PP-OCRv5_det_mobile.onnx",
        "ch_PP-OCRv5_rec_mobile.onnx",
        "ppocrv5_dict.txt");

    private static ModelFiles ResolveModelFiles(string? modelSize) =>
        OcrEngineService.NormalizeOcrModelSize(modelSize) == OcrEngineService.OcrModelMobile
            ? MobileModelFiles
            : SmallModelFiles;

    private const int DetLimitSideLen = 736;
    private const float DetThresh = 0.3f;
    private const float DetBoxThresh = 0.5f;
    private const float DetUnclipRatio = 1.6f;
    private const int DetMinSize = 3;
    private const int DetMaxCandidates = 1000;
    private const float TextScoreThresh = 0.5f;

    private const int ClsImageHeight = 48;
    private const int ClsImageWidth = 192;
    private const int ClsBatchNum = 6;
    private const float ClsThresh = 0.9f;

    private const int RecImageHeight = 48;
    private const int RecBaseWidth = 320;
    private const int RecBatchNum = 2;
    private const int RecMaxWidth = 2048;

    // DirectML specializes graphs per input shape and retains compiled kernels for each
    // distinct shape. Keep the bucket set small and cap detection input to 1024 px on
    // the long side so memory stays bounded across varied image resolutions.
    private static readonly int[] DetInputBuckets = { 384, 768, 1024 };
    private static readonly int[] RecWidthBuckets = { 320, 512, 768, 1024, 1536, 2048 };
    private static readonly int[] RecBatchBuckets = { 1, RecBatchNum };

    private static int SnapBucket(int value, int[] buckets)
    {
        foreach (int bucket in buckets)
        {
            if (value <= bucket)
                return bucket;
        }
        return buckets[^1];
    }

    private static int SnapRecWidth(int resizedWidth) => SnapBucket(resizedWidth, RecWidthBuckets);

    private static int SnapRecBatch(int count) => SnapBucket(count, RecBatchBuckets);

    private const int PreprocessMinSide = 30;
    private const int PreprocessMaxSide = 2000;
    private const int VerticalPadMinHeight = 30;
    private const float VerticalPadRatio = 8f;

    private static readonly object ModelCacheTimerGate = new();
    private static System.Threading.Timer? _modelCacheTimer;
    private static long _modelCacheDurationMs =
        (long)TimeSpan.FromMinutes(OcrEngineService.DefaultOcrModelCacheMinutes).TotalMilliseconds;
    private static int _modelCacheCleanupRunning;

    internal static TimeSpan ModelCacheDuration =>
        TimeSpan.FromMilliseconds(Interlocked.Read(ref _modelCacheDurationMs));

    internal static void ConfigureModelCache(TimeSpan duration)
    {
        long durationMs = (long)Math.Max(1000, duration.TotalMilliseconds);
        Interlocked.Exchange(ref _modelCacheDurationMs, durationMs);
        lock (ModelCacheTimerGate)
        {
            long periodMs = Math.Clamp(durationMs / 10, 1000, 5000);
            if (_modelCacheTimer == null)
            {
                _modelCacheTimer = new System.Threading.Timer(
                    _ => CleanupExpiredModelCache(), null, periodMs, periodMs);
            }
            else
            {
                _modelCacheTimer.Change(periodMs, periodMs);
            }
        }
    }

    private static void CleanupExpiredModelCache()
    {
        if (Interlocked.Exchange(ref _modelCacheCleanupRunning, 1) != 0)
            return;
        try
        {
            long durationMs = Interlocked.Read(ref _modelCacheDurationMs);
            if (durationMs > 0)
                RapidOcrEngine.EvictIdleEngines(Environment.TickCount64, durationMs);
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _modelCacheCleanupRunning, 0);
        }
    }

    /// <summary>
    /// Initializes the model sessions and warms only the small orientation classifier on a
    /// background thread. Detection and recognition shapes are compiled lazily on first use so
    /// unused large DirectML shape caches are not kept in memory for the whole session.
    /// </summary>
    internal static async Task WarmupAsync(string? modelSize = null, CancellationToken cancellationToken = default)
    {
        string resolvedModelSize = OcrEngineService.NormalizeOcrModelSize(modelSize);
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var lease = RapidOcrEngine.Acquire(resolvedModelSize);
            var engine = lease.Engine;
            var stopwatch = Stopwatch.StartNew();

            var clsInput = new float[ClsBatchNum * 3 * ClsImageHeight * ClsImageWidth];
            engine.RunCls(clsInput, ClsBatchNum, 3, ClsImageHeight, ClsImageWidth, out _);

            AppLog.Info(
                $"RapidOCR warm-up completed in {stopwatch.ElapsedMilliseconds}ms (Model={engine.ModelSize}).");
        }, cancellationToken).ConfigureAwait(false);
    }

    private sealed class TimingCollector
    {
        private readonly long _start = Stopwatch.GetTimestamp();
        private long _preprocess;
        private long _detection;
        private long _classification;
        private long _recognition;
        private long _postprocess;
        public int Tiles;

        public void AddPreprocess(long start) =>
            _preprocess += Stopwatch.GetTimestamp() - start;

        public void AddDetection(long start) =>
            _detection += Stopwatch.GetTimestamp() - start;

        public void AddClassification(long start) =>
            _classification += Stopwatch.GetTimestamp() - start;

        public void AddRecognition(long start) =>
            _recognition += Stopwatch.GetTimestamp() - start;

        public void AddPostprocess(long start) =>
            _postprocess += Stopwatch.GetTimestamp() - start;

        public OcrStageTimings Build()
        {
            double scale = 1000.0 / Stopwatch.Frequency;
            double pre = _preprocess * scale;
            double det = _detection * scale;
            double cls = _classification * scale;
            double rec = _recognition * scale;
            double post = _postprocess * scale;
            double total = (Stopwatch.GetTimestamp() - _start) * scale;
            return new OcrStageTimings
            {
                PreprocessMs = pre,
                DetectionMs = det,
                ClassificationMs = cls,
                RecognitionMs = rec,
                PostprocessMs = post,
                OtherMs = Math.Max(0, total - pre - det - cls - rec - post),
                TotalMs = total,
                Tiles = Tiles
            };
        }
    }

    /// <summary>Prepares the bitmap and runs RapidOCR, returning line-separated text.</summary>
    public static async Task<string> RecognizeAsync(Bitmap bitmap)
    {
        var details = await RecognizeDetailsAsync(bitmap).ConfigureAwait(false);
        return details.Text;
    }

    /// <summary>
    /// Runs RapidOCR and returns the recognized text together with line/word bounding
    /// boxes mapped back to the source bitmap's pixel coordinates.
    /// </summary>
    internal static async Task<(string Text, IReadOnlyList<OcrLineResult> Lines, string LanguageTag)> RecognizeDetailsAsync(
        Bitmap bitmap,
        string? languageTag = null,
        CancellationToken cancellationToken = default,
        string? modelSize = null)
    {
        var result = await RecognizeDetailsWithTimingsAsync(
            bitmap, languageTag, cancellationToken, modelSize).ConfigureAwait(false);
        return (result.Text, result.Lines, result.LanguageTag);
    }

    internal static async Task<(string Text, IReadOnlyList<OcrLineResult> Lines, string LanguageTag, OcrStageTimings Timings)> RecognizeDetailsWithTimingsAsync(
        Bitmap bitmap,
        string? languageTag = null,
        CancellationToken cancellationToken = default,
        string? modelSize = null)
    {
        string resolvedLanguage = string.IsNullOrWhiteSpace(languageTag)
            ? AutoLanguageTag
            : OcrLanguageService.ResolveSupportedTag(languageTag) ?? languageTag.Trim();
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return (string.Empty, Array.Empty<OcrLineResult>(), resolvedLanguage,
                new OcrStageTimings());
        }

        string resolvedModelSize = OcrEngineService.NormalizeOcrModelSize(modelSize);
        var timing = new TimingCollector();
        var result = await Task.Run(
                () => RecognizeCore(bitmap, resolvedModelSize, cancellationToken, timing), cancellationToken)
            .ConfigureAwait(false);
        var timings = timing.Build();
        if (string.Equals(Environment.GetEnvironmentVariable("IRECORD_OCR_TIMING"), "1",
                StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Info(
                $"RapidOCR timing total={timings.TotalMs:F1}ms pre={timings.PreprocessMs:F1} " +
                $"det={timings.DetectionMs:F1} cls={timings.ClassificationMs:F1} " +
                $"rec={timings.RecognitionMs:F1} post={timings.PostprocessMs:F1} " +
                $"other={timings.OtherMs:F1} tiles={timings.Tiles}");
        }
        return (result.Text, result.Lines, resolvedLanguage, timings);
    }

    private static (string Text, IReadOnlyList<OcrLineResult> Lines) RecognizeCore(
        Bitmap bitmap, string modelSize, CancellationToken cancellationToken, TimingCollector timing)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long start = Stopwatch.GetTimestamp();
        using var source = OcrImage.FromBitmap(bitmap);
        timing.AddPreprocess(start);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = RapidOcrEngine.Acquire(modelSize);
        return RecognizeImage(source, lease.Engine, cancellationToken, timing);
    }

    private static (string Text, IReadOnlyList<OcrLineResult> Lines) RecognizeImage(
        OcrImage source, RapidOcrEngine engine, CancellationToken cancellationToken, TimingCollector timing)
    {
        if (ShouldTile(source, out bool horizontal))
            return RecognizeTiled(source, horizontal, engine, cancellationToken, timing);

        var rawLines = RecognizeSingleLines(source, engine, cancellationToken, timing);
        long start = Stopwatch.GetTimestamp();
        var lines = FinalizeLines(rawLines);
        string text = string.Join(Environment.NewLine, lines.Select(line => line.Text)).Trim();
        timing.AddPostprocess(start);
        return (text, lines);
    }

    private static bool ShouldTile(OcrImage source, out bool horizontal)
    {
        horizontal = false;
        if (source.Width > PreprocessMaxSide * 2 && source.Width > source.Height * 6)
        {
            horizontal = true;
            return true;
        }
        if (source.Height > PreprocessMaxSide * 2 && source.Height > source.Width * 6)
            return true;
        return false;
    }

    private static (string Text, IReadOnlyList<OcrLineResult> Lines) RecognizeTiled(
        OcrImage source, bool horizontal, RapidOcrEngine engine, CancellationToken cancellationToken,
        TimingCollector timing)
    {
        int longSide = horizontal ? source.Width : source.Height;
        int shortSide = horizontal ? source.Height : source.Width;
        int tileLength = Math.Min(PreprocessMaxSide, longSide);
        int overlap = Math.Min(200, Math.Max(16, shortSide / 2));
        if (tileLength <= overlap + 32)
            overlap = 0;

        var allLines = new List<OcrLineResult>();
        int position = 0;
        while (position < longSide)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = Math.Min(tileLength, longSide - position);
            if (position + length < longSide && longSide - (position + length) <= overlap)
                length = longSide - position;

            long cropStart = Stopwatch.GetTimestamp();
            using var tile = horizontal
                ? source.Crop(position, 0, length, source.Height)
                : source.Crop(0, position, source.Width, length);
            timing.AddPreprocess(cropStart);
            var tileLines = RecognizeSingleLines(tile, engine, cancellationToken, timing);
            allLines.AddRange(ShiftLines(tileLines,
                horizontal ? position : 0,
                horizontal ? 0 : position));

            if (position + length >= longSide)
                break;
            int next = position + length - overlap;
            if (next <= position)
                next = position + length;
            position = next;
        }

        long finalStart = Stopwatch.GetTimestamp();
        var lines = FinalizeLines(allLines);
        string text = string.Join(Environment.NewLine, lines.Select(line => line.Text)).Trim();
        timing.AddPostprocess(finalStart);
        return (text, lines);
    }

    private static List<OcrLineResult> RecognizeSingleLines(
        OcrImage source, RapidOcrEngine engine, CancellationToken cancellationToken, TimingCollector timing)
    {
        timing.Tiles++;
        long stageStart = Stopwatch.GetTimestamp();
        var (processed, ratioH, ratioW) = PreprocessWithinBounds(source);
        int padTop = 0;
        OcrImage detSource = processed;
        try
        {
            if (processed.Height <= VerticalPadMinHeight ||
                processed.Width / (float)processed.Height > VerticalPadRatio)
            {
                int newHeight = Math.Max((int)(processed.Width / VerticalPadRatio), VerticalPadMinHeight) * 2;
                int pad = Math.Abs(newHeight - processed.Height) / 2;
                if (pad > 0)
                {
                    detSource = processed.PadVertical(pad);
                    padTop = pad;
                }
            }
            timing.AddPreprocess(stageStart);

            cancellationToken.ThrowIfCancellationRequested();
            var detBoxes = DetectBoxes(engine, detSource, cancellationToken, timing);

            // Map detection boxes from the padded/preprocessed image back to source coordinates.
            stageStart = Stopwatch.GetTimestamp();
            var sourceBoxes = new List<TextBox>(detBoxes.Count);
            foreach (var box in detBoxes)
            {
                double x0 = box.X * ratioW;
                double y0 = (box.Y - padTop) * ratioH;
                double x1 = (box.X + box.Width) * ratioW;
                double y1 = (box.Y + box.Height - padTop) * ratioH;

                int left = Math.Clamp((int)Math.Floor(x0), 0, source.Width);
                int top = Math.Clamp((int)Math.Floor(y0), 0, source.Height);
                int right = Math.Clamp((int)Math.Ceiling(x1), 0, source.Width);
                int bottom = Math.Clamp((int)Math.Ceiling(y1), 0, source.Height);
                int width = right - left;
                int height = bottom - top;
                if (width <= DetMinSize || height <= DetMinSize)
                    continue;
                sourceBoxes.Add(new TextBox(left, top, width, height));
            }

            if (sourceBoxes.Count == 0)
            {
                timing.AddPostprocess(stageStart);
                return new List<OcrLineResult>();
            }

            sourceBoxes = SortAndMergeBoxes(sourceBoxes);
            timing.AddPostprocess(stageStart);
            cancellationToken.ThrowIfCancellationRequested();

            // Crop each detected text region from the original resolution source image.
            stageStart = Stopwatch.GetTimestamp();
            var crops = new List<CropItem>(sourceBoxes.Count);
            foreach (var box in sourceBoxes)
            {
                var crop = source.Crop(box.X, box.Y, box.Width, box.Height);
                if (crop.Height / (float)crop.Width >= 1.5f)
                    crop = crop.Rotate90CounterClockwise();
                crops.Add(new CropItem(box, crop));
            }
            timing.AddPreprocess(stageStart);

            cancellationToken.ThrowIfCancellationRequested();
            ClassifyAndRotate(engine, crops, cancellationToken, timing);

            cancellationToken.ThrowIfCancellationRequested();
            var recognized = RecognizeCrops(engine, crops, cancellationToken, timing);

            stageStart = Stopwatch.GetTimestamp();
            var lines = new List<OcrLineResult>(recognized.Count);
            foreach (var item in recognized)
            {
                if (string.IsNullOrWhiteSpace(item.Text))
                    continue;
                var box = new OcrBoundingBox
                {
                    X = item.Box.X,
                    Y = item.Box.Y,
                    Width = item.Box.Width,
                    Height = item.Box.Height
                };
                lines.Add(new OcrLineResult
                {
                    Text = item.Text,
                    BoundingBox = box,
                    Words = BuildWords(item.Text, box)
                });
            }
            timing.AddPostprocess(stageStart);
            return lines;
        }
        finally
        {
            if (!ReferenceEquals(detSource, processed))
                detSource.Dispose();
            processed.Dispose();
        }
    }

    private static IEnumerable<OcrLineResult> ShiftLines(
        IReadOnlyList<OcrLineResult> lines, int offsetX, int offsetY)
    {
        foreach (var line in lines)
        {
            var box = line.BoundingBox == null ? null : ShiftBox(line.BoundingBox, offsetX, offsetY);
            var words = line.Words.Select(word => new OcrWordResult
            {
                Text = word.Text,
                BoundingBox = word.BoundingBox == null ? null : ShiftBox(word.BoundingBox, offsetX, offsetY)
            }).ToList();
            yield return new OcrLineResult { Text = line.Text, BoundingBox = box, Words = words };
        }
    }

    private static OcrBoundingBox ShiftBox(OcrBoundingBox box, int offsetX, int offsetY) => new()
    {
        X = box.X + offsetX,
        Y = box.Y + offsetY,
        Width = box.Width,
        Height = box.Height
    };

    private static List<OcrLineResult> FinalizeLines(List<OcrLineResult> lines)
    {
        if (lines.Count <= 1)
            return lines;

        var ordered = SortLines(lines);
        var deduped = new List<OcrLineResult>(ordered.Count);
        foreach (var line in ordered)
        {
            bool duplicate = deduped.Any(existing =>
                IoU(existing.BoundingBox, line.BoundingBox) >= 0.5 &&
                string.Equals(CompactText(existing.Text), CompactText(line.Text), StringComparison.Ordinal));
            if (!duplicate)
                deduped.Add(line);
        }

        var merged = new List<OcrLineResult>();
        foreach (var line in deduped)
        {
            if (merged.Count > 0 && CanMergeOnLine(merged[^1], line))
                merged[^1] = MergeLines(merged[^1], line);
            else
                merged.Add(line);
        }
        return merged;
    }

    private static List<OcrLineResult> SortLines(List<OcrLineResult> lines)
    {
        var remaining = lines
            .Select((line, index) => (line, index, box: line.BoundingBox ?? new OcrBoundingBox()))
            .OrderBy(item => item.box.Y)
            .ThenBy(item => item.box.X)
            .ThenBy(item => item.index)
            .ToList();

        var result = new List<OcrLineResult>(remaining.Count);
        int index = 0;
        while (index < remaining.Count)
        {
            var first = remaining[index++];
            int rowTop = first.box.Y;
            int rowBottom = first.box.Y + first.box.Height;
            var row = new List<(OcrLineResult line, int index, OcrBoundingBox box)> { first };
            while (index < remaining.Count)
            {
                var next = remaining[index];
                int overlap = Math.Min(rowBottom, next.box.Y + next.box.Height) - Math.Max(rowTop, next.box.Y);
                int minHeight = Math.Min(rowBottom - rowTop, next.box.Height);
                if (minHeight <= 0 || overlap < minHeight * 0.5)
                    break;
                row.Add(next);
                rowTop = Math.Min(rowTop, next.box.Y);
                rowBottom = Math.Max(rowBottom, next.box.Y + next.box.Height);
                index++;
            }
            result.AddRange(row
                .OrderBy(item => item.box.X)
                .ThenBy(item => item.index)
                .Select(item => item.line));
        }
        return result;
    }

    private static bool CanMergeOnLine(OcrLineResult a, OcrLineResult b)
    {
        var ba = a.BoundingBox;
        var bb = b.BoundingBox;
        if (ba == null || bb == null || ba.Width <= 0 || ba.Height <= 0 || bb.Width <= 0 || bb.Height <= 0)
            return false;
        int overlap = Math.Min(ba.Y + ba.Height, bb.Y + bb.Height) - Math.Max(ba.Y, bb.Y);
        int minHeight = Math.Min(ba.Height, bb.Height);
        if (minHeight <= 0 || overlap < minHeight * 0.6)
            return false;
        int gap = Math.Max(ba.X, bb.X) - Math.Min(ba.X + ba.Width, bb.X + bb.Width);
        int maxHeight = Math.Max(ba.Height, bb.Height);
        return gap <= Math.Max(4, (int)(maxHeight * 0.5));
    }

    private static OcrLineResult MergeLines(OcrLineResult a, OcrLineResult b)
    {
        var ba = a.BoundingBox!;
        var bb = b.BoundingBox!;
        int x0 = Math.Min(ba.X, bb.X);
        int y0 = Math.Min(ba.Y, bb.Y);
        int x1 = Math.Max(ba.X + ba.Width, bb.X + bb.Width);
        int y1 = Math.Max(ba.Y + ba.Height, bb.Y + bb.Height);
        string left = a.Text.TrimEnd();
        string right = b.Text.TrimStart();
        string text = left.Length == 0 ? right : right.Length == 0 ? left : JoinText(left, right);
        var words = a.Words.Concat(b.Words).ToList();
        return new OcrLineResult
        {
            Text = text,
            BoundingBox = new OcrBoundingBox { X = x0, Y = y0, Width = x1 - x0, Height = y1 - y0 },
            Words = words
        };
    }

    private static string JoinText(string left, string right)
    {
        char lc = left[^1];
        char rc = right[0];
        return IsCjk(lc) && IsCjk(rc) ? left + right : left + " " + right;
    }

    private static bool IsCjk(char ch) =>
        (ch >= 0x3400 && ch <= 0x9FFF) ||
        (ch >= 0xF900 && ch <= 0xFAFF) ||
        (ch >= 0x3040 && ch <= 0x30FF) ||
        (ch >= 0xAC00 && ch <= 0xD7AF);

    private static string CompactText(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : new string(text.Where(ch => !char.IsWhiteSpace(ch)).ToArray());

    private static double IoU(OcrBoundingBox? a, OcrBoundingBox? b)
    {
        if (a == null || b == null)
            return 0;
        int x0 = Math.Max(a.X, b.X);
        int y0 = Math.Max(a.Y, b.Y);
        int x1 = Math.Min(a.X + a.Width, b.X + b.Width);
        int y1 = Math.Min(a.Y + a.Height, b.Y + b.Height);
        if (x1 <= x0 || y1 <= y0)
            return 0;
        double intersection = (double)(x1 - x0) * (y1 - y0);
        double union = (double)a.Width * a.Height + (double)b.Width * b.Height - intersection;
        return union <= 0 ? 0 : intersection / union;
    }

    private static (OcrImage Image, double RatioH, double RatioW) PreprocessWithinBounds(OcrImage source)
    {
        int originalWidth = source.Width;
        int originalHeight = source.Height;
        OcrImage current = source;

        int maxSide = Math.Max(current.Width, current.Height);
        if (maxSide > PreprocessMaxSide)
        {
            double scale = PreprocessMaxSide / (double)maxSide;
            int newH = RoundTo32(current.Height * scale);
            int newW = RoundTo32(current.Width * scale);
            if (newH > 0 && newW > 0)
            {
                var resized = current.Resize(newW, newH);
                current = resized;
            }
        }

        int minSide = Math.Min(current.Width, current.Height);
        if (minSide > 0 && minSide < PreprocessMinSide)
        {
            double scale = PreprocessMinSide / (double)minSide;
            int newH = RoundTo32(current.Height * scale);
            int newW = RoundTo32(current.Width * scale);
            if (newH > 0 && newW > 0 &&
                Math.Max(newH, newW) <= PreprocessMaxSide * 2)
            {
                var resized = current.Resize(newW, newH);
                current = resized;
            }
        }

        double ratioH = originalHeight / (double)current.Height;
        double ratioW = originalWidth / (double)current.Width;
        return (current, ratioH, ratioW);
    }

    private static int RoundTo32(double value)
    {
        int rounded = (int)Math.Round(value / 32.0, MidpointRounding.ToEven) * 32;
        return Math.Max(0, rounded);
    }

    private static List<TextBox> DetectBoxes(
        RapidOcrEngine engine, OcrImage image, CancellationToken cancellationToken, TimingCollector timing)
    {
        long stageStart = Stopwatch.GetTimestamp();
        int h = image.Height;
        int w = image.Width;
        double ratio;
        if (Math.Min(h, w) < DetLimitSideLen)
        {
            ratio = h < w ? DetLimitSideLen / (double)h : DetLimitSideLen / (double)w;
        }
        else
        {
            ratio = 1.0;
        }

        int naturalH = RoundTo32(h * ratio);
        int naturalW = RoundTo32(w * ratio);
        if (naturalH <= 0 || naturalW <= 0)
            return new List<TextBox>();

        int maxNatural = Math.Max(naturalH, naturalW);
        int maxBucket = DetInputBuckets[^1];
        if (maxNatural > maxBucket)
        {
            double capScale = maxBucket / (double)maxNatural;
            naturalH = RoundTo32(naturalH * capScale);
            naturalW = RoundTo32(naturalW * capScale);
        }

        int usedH = Math.Max(1, naturalH);
        int usedW = Math.Max(1, naturalW);
        int detH = SnapBucket(usedH, DetInputBuckets);
        int detW = SnapBucket(usedW, DetInputBuckets);

        using var resized = image.Resize(usedW, usedH);
        int inputLength = 3 * detH * detW;
        float[] inputData = ArrayPool<float>.Shared.Rent(inputLength);
        float[] pred;
        int[] outDims;
        try
        {
            Array.Clear(inputData, 0, inputLength);
            FillNormalizedChw(inputData, 0, detH, detW, resized, 0, 0, usedW, usedH);
            timing.AddPreprocess(stageStart);
            cancellationToken.ThrowIfCancellationRequested();

            stageStart = Stopwatch.GetTimestamp();
            pred = engine.RunDet(inputData, 1, 3, detH, detW, out outDims);
            timing.AddDetection(stageStart);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(inputData);
        }
        stageStart = Stopwatch.GetTimestamp();
        int predH = outDims.Length >= 4 ? outDims[2] : detH;
        int predW = outDims.Length >= 4 ? outDims[3] : detW;
        if (predH <= 0 || predW <= 0)
        {
            timing.AddPostprocess(stageStart);
            return new List<TextBox>();
        }

        int count = predH * predW;
        byte[] seg = new byte[count];
        for (int i = 0; i < count && i < pred.Length; i++)
            seg[i] = pred[i] > DetThresh ? (byte)1 : (byte)0;

        // 2x2 dilation with OpenCV's default anchor (1,1) for a 2x2 kernel.
        byte[] mask = new byte[count];
        for (int y = 0; y < predH; y++)
        {
            int row = y * predW;
            int prevRow = row - predW;
            for (int x = 0; x < predW; x++)
            {
                byte v = seg[row + x];
                if (v == 0 && x > 0) v = seg[row + x - 1];
                if (v == 0 && y > 0) v = seg[prevRow + x];
                if (v == 0 && y > 0 && x > 0) v = seg[prevRow + x - 1];
                mask[row + x] = v;
            }
        }

        var rawBoxes = new List<TextBox>();
        int[] stack = new int[count];
        int candidates = 0;
        double scaleX = image.Width * detW / ((double)usedW * predW);
        double scaleY = image.Height * detH / ((double)usedH * predH);

        for (int start = 0; start < count && candidates < DetMaxCandidates; start++)
        {
            if (mask[start] == 0)
                continue;

            cancellationToken.ThrowIfCancellationRequested();
            int top = 0;
            stack[top++] = start;
            mask[start] = 0;
            int minX = predW, minY = predH, maxX = -1, maxY = -1;
            while (top > 0)
            {
                int idx = stack[--top];
                int y = idx / predW;
                int x = idx - y * predW;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;

                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= predH) continue;
                    int nrow = ny * predW;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx;
                        if (nx < 0 || nx >= predW) continue;
                        int nidx = nrow + nx;
                        if (mask[nidx] == 0) continue;
                        mask[nidx] = 0;
                        stack[top++] = nidx;
                    }
                }
            }

            candidates++;
            int boxW = maxX - minX + 1;
            int boxH = maxY - minY + 1;
            if (Math.Min(boxW, boxH) < DetMinSize)
                continue;

            double probSum = 0;
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * predW;
                for (int x = minX; x <= maxX; x++)
                    probSum += pred[row + x];
            }
            double score = probSum / (boxW * boxH);
            if (score < DetBoxThresh)
                continue;

            double area = (double)boxW * boxH;
            double perimeter = 2.0 * (boxW + boxH);
            double distance = area * DetUnclipRatio / perimeter;
            double ux0 = minX - distance;
            double uy0 = minY - distance;
            double ux1 = maxX + 1 + distance;
            double uy1 = maxY + 1 + distance;
            if (Math.Min(ux1 - ux0, uy1 - uy0) < DetMinSize + 2)
                continue;

            int x0 = Math.Clamp((int)Math.Round(ux0 * scaleX), 0, image.Width);
            int y0 = Math.Clamp((int)Math.Round(uy0 * scaleY), 0, image.Height);
            int x1 = Math.Clamp((int)Math.Round(ux1 * scaleX), 0, image.Width);
            int y1 = Math.Clamp((int)Math.Round(uy1 * scaleY), 0, image.Height);
            if (x1 - x0 <= DetMinSize || y1 - y0 <= DetMinSize)
                continue;

            rawBoxes.Add(new TextBox(x0, y0, x1 - x0, y1 - y0));
        }

        timing.AddPostprocess(stageStart);
        return rawBoxes;
    }

    private static List<TextBox> SortAndMergeBoxes(List<TextBox> boxes)
    {
        if (boxes.Count == 0)
            return boxes;
        var sorted = SortBoxes(boxes);
        var merged = new List<TextBox>(sorted.Count);
        foreach (var box in sorted)
        {
            if (merged.Count > 0 && CanMergeBoxes(merged[^1], box))
                merged[^1] = UnionBox(merged[^1], box);
            else
                merged.Add(box);
        }
        return merged;
    }

    private static List<TextBox> SortBoxes(List<TextBox> boxes)
    {
        if (boxes.Count <= 1)
            return boxes;

        // Group boxes into visual rows by vertical overlap, then order each row left to right.
        var remaining = boxes
            .Select((box, index) => (box, index))
            .OrderBy(item => item.box.Y)
            .ThenBy(item => item.box.X)
            .ThenBy(item => item.index)
            .ToList();

        var result = new List<TextBox>(remaining.Count);
        int index = 0;
        while (index < remaining.Count)
        {
            var first = remaining[index++].box;
            int rowTop = first.Y;
            int rowBottom = first.Y + first.Height;
            var row = new List<TextBox> { first };
            while (index < remaining.Count)
            {
                var next = remaining[index].box;
                int overlap = Math.Min(rowBottom, next.Y + next.Height) - Math.Max(rowTop, next.Y);
                int minHeight = Math.Min(rowBottom - rowTop, next.Height);
                if (minHeight <= 0 || overlap < minHeight * 0.5)
                    break;
                row.Add(next);
                rowTop = Math.Min(rowTop, next.Y);
                rowBottom = Math.Max(rowBottom, next.Y + next.Height);
                index++;
            }
            result.AddRange(row.OrderBy(box => box.X));
        }
        return result;
    }

    private static bool CanMergeBoxes(TextBox a, TextBox b)
    {
        if (a.Width <= 0 || a.Height <= 0 || b.Width <= 0 || b.Height <= 0)
            return false;
        int overlap = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        int minHeight = Math.Min(a.Height, b.Height);
        if (minHeight <= 0 || overlap < minHeight * 0.6)
            return false;
        int gap = Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width);
        int maxHeight = Math.Max(a.Height, b.Height);
        return gap <= Math.Max(4, (int)(maxHeight * 0.5));
    }

    private static TextBox UnionBox(TextBox a, TextBox b)
    {
        int x0 = Math.Min(a.X, b.X);
        int y0 = Math.Min(a.Y, b.Y);
        int x1 = Math.Max(a.X + a.Width, b.X + b.Width);
        int y1 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new TextBox(x0, y0, x1 - x0, y1 - y0);
    }

    private static void ClassifyAndRotate(
        RapidOcrEngine engine, List<CropItem> crops, CancellationToken cancellationToken, TimingCollector timing)
    {
        if (crops.Count == 0)
            return;

        long stageStart = Stopwatch.GetTimestamp();
        var order = Enumerable.Range(0, crops.Count)
            .OrderBy(index => crops[index].Image.Width / (float)crops[index].Image.Height)
            .ToArray();
        timing.AddPreprocess(stageStart);

        for (int batchStart = 0; batchStart < order.Length; batchStart += ClsBatchNum)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int batchCount = Math.Min(ClsBatchNum, order.Length - batchStart);
            int planeSize = ClsImageHeight * ClsImageWidth;
            // Always run the fixed batch shape so DirectML does not recompile for the tail batch.
            float[] inputData = new float[ClsBatchNum * 3 * planeSize];

            stageStart = Stopwatch.GetTimestamp();
            for (int b = 0; b < batchCount; b++)
            {
                var crop = crops[order[batchStart + b]].Image;
                // PP-OCRv4 cls (48x192) classifies the middle 4:1 section of long lines
                // instead of squeezing the complete line into the model width.
                if (crop.Width > crop.Height * (ClsImageWidth / (double)ClsImageHeight))
                {
                    int keepWidth = (int)Math.Ceiling(crop.Height * (ClsImageWidth / (double)ClsImageHeight));
                    int left = (crop.Width - keepWidth) / 2;
                    using var middle = crop.Crop(left, 0, keepWidth, crop.Height);
                    double middleRatio = middle.Width / (double)middle.Height;
                    int middleWidth = Math.Min(ClsImageWidth, (int)Math.Ceiling(ClsImageHeight * middleRatio));
                    if (middleWidth < 1) middleWidth = 1;
                    using var middleResized = middle.Resize(middleWidth, ClsImageHeight);
                    FillNormalizedChw(inputData, b * 3 * planeSize, ClsImageHeight, ClsImageWidth,
                        middleResized, 0, 0, middleWidth, ClsImageHeight);
                    continue;
                }

                double ratio = crop.Width / (double)crop.Height;
                int resizedW = Math.Min(ClsImageWidth, (int)Math.Ceiling(ClsImageHeight * ratio));
                if (resizedW < 1) resizedW = 1;
                using var resized = crop.Resize(resizedW, ClsImageHeight);
                FillNormalizedChw(inputData, b * 3 * planeSize, ClsImageHeight, ClsImageWidth,
                    resized, 0, 0, resizedW, ClsImageHeight);
            }
            timing.AddPreprocess(stageStart);

            stageStart = Stopwatch.GetTimestamp();
            float[] output = engine.RunCls(inputData, ClsBatchNum, 3, ClsImageHeight, ClsImageWidth, out _);
            timing.AddClassification(stageStart);
            stageStart = Stopwatch.GetTimestamp();
            for (int b = 0; b < batchCount; b++)
            {
                int offset = b * 2;
                if (offset + 1 >= output.Length)
                    continue;
                float p0 = output[offset];
                float p1 = output[offset + 1];
                int label = p1 >= p0 ? 1 : 0;
                float confidence = label == 1 ? p1 : p0;
                if (label == 1 && confidence > ClsThresh)
                {
                    int cropIndex = order[batchStart + b];
                    var rotated = crops[cropIndex].Image.Rotate180();
                    crops[cropIndex].Image.Dispose();
                    crops[cropIndex] = crops[cropIndex] with { Image = rotated };
                }
            }
            timing.AddPostprocess(stageStart);
        }
    }

    private static List<RecognizedItem> RecognizeCrops(
        RapidOcrEngine engine, List<CropItem> crops, CancellationToken cancellationToken, TimingCollector timing)
    {
        var results = new RecognizedItem?[crops.Count];
        long stageStart = Stopwatch.GetTimestamp();
        var order = Enumerable.Range(0, crops.Count)
            .OrderBy(index => crops[index].Image.Width / (float)crops[index].Image.Height)
            .ThenBy(index => index)
            .ToArray();
        timing.AddPreprocess(stageStart);

        for (int batchStart = 0; batchStart < order.Length; batchStart += RecBatchNum)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int batchCount = Math.Min(RecBatchNum, order.Length - batchStart);
            int batchSize = SnapRecBatch(batchCount);
            stageStart = Stopwatch.GetTimestamp();
            int maxResizedWidth = 1;
            for (int b = 0; b < batchCount; b++)
            {
                var crop = crops[order[batchStart + b]].Image;
                int resizedW = (int)Math.Ceiling(RecImageHeight * (crop.Width / (double)crop.Height));
                resizedW = Math.Clamp(resizedW, 1, RecMaxWidth);
                if (resizedW > maxResizedWidth)
                    maxResizedWidth = resizedW;
            }
            int imgW = SnapRecWidth(maxResizedWidth);
            int planeSize = RecImageHeight * imgW;
            int inputLength = batchSize * 3 * planeSize;
            float[] inputData = ArrayPool<float>.Shared.Rent(inputLength);
            float[] output;
            int[] outDims;
            try
            {
                Array.Clear(inputData, 0, inputLength);
                for (int b = 0; b < batchCount; b++)
                {
                    var crop = crops[order[batchStart + b]].Image;
                    double ratio = crop.Width / (double)crop.Height;
                    int resizedW = (int)Math.Ceiling(RecImageHeight * ratio);
                    resizedW = Math.Clamp(resizedW, 1, imgW);
                    using var resized = crop.Resize(resizedW, RecImageHeight);
                    FillNormalizedChw(inputData, b * 3 * planeSize, RecImageHeight, imgW,
                        resized, 0, 0, resizedW, RecImageHeight);
                }
                timing.AddPreprocess(stageStart);

                stageStart = Stopwatch.GetTimestamp();
                output = engine.RunRec(inputData, batchSize, 3, RecImageHeight, imgW, out outDims);
                timing.AddRecognition(stageStart);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(inputData);
            }

            stageStart = Stopwatch.GetTimestamp();
            if (outDims.Length < 3)
            {
                timing.AddPostprocess(stageStart);
                continue;
            }
            int timeSteps = outDims[1];
            int classes = outDims[2];
            if (timeSteps <= 0 || classes <= 0)
            {
                timing.AddPostprocess(stageStart);
                continue;
            }

            for (int b = 0; b < batchCount; b++)
            {
                var (text, score) = DecodeCtc(engine.Characters, output,
                    b * timeSteps * classes, timeSteps, classes);
                int cropIndex = order[batchStart + b];
                results[cropIndex] = new RecognizedItem(crops[cropIndex].Box, text, score);
            }
            timing.AddPostprocess(stageStart);
        }

        long finalStart = Stopwatch.GetTimestamp();
        var recognized = new List<RecognizedItem>(crops.Count);
        for (int i = 0; i < results.Length; i++)
        {
            var item = results[i];
            if (item == null)
                continue;
            if (string.IsNullOrWhiteSpace(item.Text) || item.Score < TextScoreThresh)
                continue;
            recognized.Add(item);
        }
        timing.AddPostprocess(finalStart);
        return recognized;
    }

    private static (string Text, float Score) DecodeCtc(
        IReadOnlyList<string> characters, float[] output, int offset, int timeSteps, int classes)
    {
        var builder = new StringBuilder();
        double confidenceSum = 0;
        int confidenceCount = 0;
        int previousToken = -1;
        int maxClass = Math.Min(classes, characters.Count);

        for (int t = 0; t < timeSteps; t++)
        {
            int row = offset + t * classes;
            int bestIndex = 0;
            float bestValue = float.NegativeInfinity;
            for (int c = 0; c < classes; c++)
            {
                float value = output[row + c];
                if (value > bestValue)
                {
                    bestValue = value;
                    bestIndex = c;
                }
            }

            int token = bestIndex;
            if (token != previousToken && token != 0 && token < maxClass)
            {
                builder.Append(characters[token]);
                confidenceSum += bestValue;
                confidenceCount++;
            }
            previousToken = token;
        }

        if (confidenceCount == 0)
            return (string.Empty, 0f);
        return (builder.ToString().Trim(), (float)(confidenceSum / confidenceCount));
    }

    private static IReadOnlyList<OcrWordResult> BuildWords(string text, OcrBoundingBox box)
    {
        var words = new List<OcrWordResult>();
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            if (i >= text.Length)
                break;
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
                i++;
            int end = i;
            string wordText = text.Substring(start, end - start);

            double f0 = start / (double)text.Length;
            double f1 = end / (double)text.Length;
            int x0 = box.X + (int)Math.Floor(box.Width * f0);
            int x1 = box.X + (int)Math.Ceiling(box.Width * f1);
            if (x1 <= x0) x1 = x0 + 1;
            x0 = Math.Clamp(x0, box.X, Math.Max(box.X, box.X + box.Width - 1));
            x1 = Math.Clamp(x1, x0 + 1, box.X + box.Width);
            words.Add(new OcrWordResult
            {
                Text = wordText,
                BoundingBox = new OcrBoundingBox
                {
                    X = x0,
                    Y = box.Y,
                    Width = Math.Max(1, x1 - x0),
                    Height = box.Height
                }
            });
        }

        if (words.Count == 0 && box.Width > 0 && box.Height > 0)
            words.Add(new OcrWordResult { Text = text, BoundingBox = box });
        return words;
    }

    private static readonly float[] NormalizedLut = CreateNormalizedLut();

    private static float[] CreateNormalizedLut()
    {
        var lut = new float[256];
        for (int i = 0; i < lut.Length; i++)
            lut[i] = (i - 127.5f) / 127.5f;
        return lut;
    }

    private static void FillNormalizedChw(
        float[] destination, int destinationOffset, int tensorHeight, int tensorWidth,
        OcrImage image, int sourceX, int sourceY, int usedWidth, int usedHeight)
    {
        int planeSize = tensorHeight * tensorWidth;
        byte[] bgr = image.Bgr;
        int imageWidth = image.Width;
        float[] lut = NormalizedLut;

        void FillRow(int y)
        {
            int destRow = destinationOffset + y * tensorWidth;
            int srcRow = ((sourceY + y) * imageWidth + sourceX) * 3;
            int destBlue = destRow;
            int destGreen = destRow + planeSize;
            int destRed = destRow + 2 * planeSize;
            for (int x = 0; x < usedWidth; x++)
            {
                int src = srcRow + x * 3;
                destination[destBlue + x] = lut[bgr[src]];
                destination[destGreen + x] = lut[bgr[src + 1]];
                destination[destRed + x] = lut[bgr[src + 2]];
            }
        }

        if ((long)usedWidth * usedHeight >= 65536)
            Parallel.For(0, usedHeight, FillRow);
        else
            for (int y = 0; y < usedHeight; y++)
                FillRow(y);
    }

    private readonly record struct TextBox(int X, int Y, int Width, int Height);

    private sealed record CropItem(TextBox Box, OcrImage Image);

    private sealed record RecognizedItem(TextBox Box, string Text, float Score);

    private enum SessionKind
    {
        Det,
        Rec,
        Cls
    }

    private sealed class RapidOcrSessionSet : IDisposable
    {
        private readonly InferenceSession _det;
        private readonly InferenceSession _rec;
        private readonly InferenceSession _cls;
        private readonly string _detInputName;
        private readonly string _recInputName;
        private readonly string _clsInputName;
        private readonly SessionOptions _options;
        private int _disposed;
        private static readonly object DirectMlRunGate = new();

        public bool IsDirectMl { get; }
        public IReadOnlyList<string> Characters { get; }

        public RapidOcrSessionSet(
            string detPath, string recPath, string clsPath, string dictPath, bool useDirectMl)
        {
            IsDirectMl = useDirectMl;
            _options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                EnableCpuMemArena = false,
                LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
            };
            InferenceSession? det = null;
            InferenceSession? rec = null;
            InferenceSession? cls = null;
            try
            {
                if (useDirectMl)
                    _options.AppendExecutionProvider_DML(0);

                det = new InferenceSession(detPath, _options);
                rec = new InferenceSession(recPath, _options);
                cls = new InferenceSession(clsPath, _options);
                _det = det;
                _rec = rec;
                _cls = cls;
                _detInputName = det.InputMetadata.Keys.First();
                _recInputName = rec.InputMetadata.Keys.First();
                _clsInputName = cls.InputMetadata.Keys.First();
                Characters = RapidOcrEngine.LoadCharacters(recPath, dictPath, rec);
            }
            catch
            {
                det?.Dispose();
                rec?.Dispose();
                cls?.Dispose();
                _options.Dispose();
                throw;
            }
        }

        public float[] Run(SessionKind kind, float[] data, int[] dims, out int[] outputDims)
        {
            // DirectML sessions are not safe for concurrent Run calls on the same device.
            if (IsDirectMl)
            {
                lock (DirectMlRunGate)
                {
                    return RunCore(kind, data, dims, out outputDims);
                }
            }
            return RunCore(kind, data, dims, out outputDims);
        }

        private float[] RunCore(SessionKind kind, float[] data, int[] dims, out int[] outputDims)
        {
            var (session, inputName) = kind switch
            {
                SessionKind.Det => (_det, _detInputName),
                SessionKind.Rec => (_rec, _recInputName),
                SessionKind.Cls => (_cls, _clsInputName),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            int length = 1;
            foreach (int dim in dims)
                length *= dim;
            var tensor = new DenseTensor<float>(data.AsMemory(0, length), dims);
            var input = NamedOnnxValue.CreateFromTensor(inputName, tensor);
            using var outputs = session.Run(new[] { input });
            var outputTensor = outputs[0].AsTensor<float>();
            outputDims = outputTensor.Dimensions.ToArray();
            var dense = outputTensor.ToDenseTensor();
            return dense.Buffer.Span.ToArray();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _det?.Dispose();
            _rec?.Dispose();
            _cls?.Dispose();
            _options?.Dispose();
        }
    }

    private sealed class RapidOcrEngine
    {
        private static readonly ConcurrentDictionary<string, Lazy<RapidOcrEngine>> Engines =
            new(StringComparer.OrdinalIgnoreCase);

        public static RapidOcrEngine Instance => Get(OcrEngineService.OcrModelSmall);

        public static RapidOcrEngine Get(string? modelSize)
        {
            string normalized = OcrEngineService.NormalizeOcrModelSize(modelSize);
            return Engines.GetOrAdd(normalized, key => new Lazy<RapidOcrEngine>(
                () => new RapidOcrEngine(key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        }

        internal static Lease Acquire(string? modelSize)
        {
            string normalized = OcrEngineService.NormalizeOcrModelSize(modelSize);
            while (true)
            {
                var lazy = Engines.GetOrAdd(normalized, key => new Lazy<RapidOcrEngine>(
                    () => new RapidOcrEngine(key), LazyThreadSafetyMode.ExecutionAndPublication));
                RapidOcrEngine engine;
                try
                {
                    engine = lazy.Value;
                }
                catch
                {
                    RemoveEngineEntry(normalized, lazy);
                    throw;
                }

                if (engine.TryAcquire())
                    return new Lease(engine);
                RemoveEngineEntry(normalized, lazy);
            }
        }

        internal static int EvictIdleEngines(long nowMs, long idleTimeoutMs)
        {
            int removed = 0;
            foreach (var pair in Engines)
            {
                var lazy = pair.Value;
                if (!lazy.IsValueCreated)
                    continue;
                RapidOcrEngine engine;
                try
                {
                    engine = lazy.Value;
                }
                catch
                {
                    RemoveEngineEntry(pair.Key, lazy);
                    continue;
                }

                if (!engine.TryEvict(nowMs, idleTimeoutMs))
                    continue;
                if (RemoveEngineEntry(pair.Key, lazy))
                {
                    removed++;
                    AppLog.Info($"RapidOCR idle model cache expired and released (Model={engine.ModelSize}).");
                }
            }
            return removed;
        }

        private static bool RemoveEngineEntry(string key, Lazy<RapidOcrEngine> lazy) =>
            ((ICollection<KeyValuePair<string, Lazy<RapidOcrEngine>>>)Engines)
                .Remove(new KeyValuePair<string, Lazy<RapidOcrEngine>>(key, lazy));

        internal sealed class Lease : IDisposable
        {
            private RapidOcrEngine? _engine;
            private int _disposed;

            public Lease(RapidOcrEngine engine)
            {
                _engine = engine;
            }

            public RapidOcrEngine Engine =>
                _engine ?? throw new ObjectDisposedException(nameof(Lease));

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;
                Interlocked.Exchange(ref _engine, null)?.Release();
            }
        }

        private readonly string _modelSize;
        private readonly string _detPath;
        private readonly string _recPath;
        private readonly string _clsPath;
        private readonly string _dictPath;
        private readonly object _providerGate = new();
        private readonly object _lifecycleGate = new();
        // Sessions replaced after a runtime DirectML failure are kept alive until the
        // active recognition finishes; they are disposed when the engine is evicted.
        private readonly List<RapidOcrSessionSet> _retiredSessions = new();
        private RapidOcrSessionSet _sessions;
        private int _activeLeases;
        private bool _disposed;
        private long _lastUsedMs = Environment.TickCount64;

        public string ModelSize => _modelSize;

        public IReadOnlyList<string> Characters => Volatile.Read(ref _sessions).Characters;

        public bool IsUsingDirectMl => Volatile.Read(ref _sessions).IsDirectMl;

        public string ExecutionProviderName => IsUsingDirectMl ? "DirectML" : "CPU";

        private RapidOcrEngine(string modelSize)
        {
            _modelSize = modelSize;
            ModelFiles files = ResolveModelFiles(modelSize);
            string modelDirectory = ResolveModelDirectory(files);
            _detPath = RequireModelFile(modelDirectory, files.Det);
            _recPath = RequireModelFile(modelDirectory, files.Rec);
            _clsPath = RequireModelFile(modelDirectory, ClsModelFile);
            _dictPath = RequireModelFile(modelDirectory, files.Dict);

            bool disableDirectMl = string.Equals(
                Environment.GetEnvironmentVariable("IRECORD_OCR_DISABLE_DML"),
                "1", StringComparison.OrdinalIgnoreCase);
            if (!disableDirectMl)
            {
                try
                {
                    _sessions = new RapidOcrSessionSet(
                        _detPath, _recPath, _clsPath, _dictPath, useDirectMl: true);
                    AppLog.Info("RapidOCR initialized with DirectML execution provider. Model=" + _modelSize);
                    return;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RapidOCR DirectML initialization failed; falling back to CPU: " + ex.Message);
                }
            }
            else
            {
                AppLog.Info("RapidOCR DirectML disabled by IRECORD_OCR_DISABLE_DML; using CPU execution provider.");
            }

            try
            {
                _sessions = new RapidOcrSessionSet(
                    _detPath, _recPath, _clsPath, _dictPath, useDirectMl: false);
                AppLog.Info("RapidOCR initialized with CPU execution provider. Model=" + _modelSize);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    Localization.Format("ocr_model_load_failed", ex.Message), ex);
            }
        }

        private bool TryAcquire()
        {
            lock (_lifecycleGate)
            {
                if (_disposed)
                    return false;
                _activeLeases++;
                _lastUsedMs = Environment.TickCount64;
                return true;
            }
        }

        private void Release()
        {
            lock (_lifecycleGate)
            {
                if (_activeLeases > 0)
                    _activeLeases--;
                _lastUsedMs = Environment.TickCount64;
            }
        }

        private bool TryEvict(long nowMs, long idleTimeoutMs)
        {
            lock (_lifecycleGate)
            {
                if (_disposed || _activeLeases > 0)
                    return false;
                if (nowMs - _lastUsedMs < idleTimeoutMs)
                    return false;

                _disposed = true;
                try
                {
                    Volatile.Read(ref _sessions)?.Dispose();
                }
                catch
                {
                }
                foreach (var session in _retiredSessions)
                {
                    try
                    {
                        session.Dispose();
                    }
                    catch
                    {
                    }
                }
                _retiredSessions.Clear();
                return true;
            }
        }

        public float[] RunDet(float[] input, int batch, int channels, int height, int width, out int[] outputDims) =>
            RunWithFallback(SessionKind.Det, input, new[] { batch, channels, height, width }, out outputDims);

        public float[] RunRec(float[] input, int batch, int channels, int height, int width, out int[] outputDims) =>
            RunWithFallback(SessionKind.Rec, input, new[] { batch, channels, height, width }, out outputDims);

        public float[] RunCls(float[] input, int batch, int channels, int height, int width, out int[] outputDims) =>
            RunWithFallback(SessionKind.Cls, input, new[] { batch, channels, height, width }, out outputDims);

        private float[] RunWithFallback(
            SessionKind kind, float[] data, int[] dims, out int[] outputDims)
        {
            outputDims = Array.Empty<int>();
            var sessions = Volatile.Read(ref _sessions);
            try
            {
                return sessions.Run(kind, data, dims, out outputDims);
            }
            catch (Exception ex) when (sessions.IsDirectMl)
            {
                lock (_providerGate)
                {
                    var current = Volatile.Read(ref _sessions);
                    if (!current.IsDirectMl)
                        return current.Run(kind, data, dims, out outputDims);

                    AppLog.Warn("RapidOCR DirectML inference failed; falling back to CPU: " + ex.Message);
                    var cpu = new RapidOcrSessionSet(
                        _detPath, _recPath, _clsPath, _dictPath, useDirectMl: false);
                    _retiredSessions.Add(current);
                    Volatile.Write(ref _sessions, cpu);
                    return cpu.Run(kind, data, dims, out outputDims);
                }
            }
        }

        internal static List<string> LoadCharacters(
            string recPath, string dictPath, InferenceSession session)
        {
            var characters = new List<string>();
            try
            {
                if (session.ModelMetadata.CustomMetadataMap.TryGetValue("character", out var metadata) &&
                    !string.IsNullOrEmpty(metadata))
                {
                    characters.AddRange(SplitMetadataCharacters(metadata));
                }
            }
            catch
            {
                characters.Clear();
            }

            int expectedCount = 0;
            if (session.OutputMetadata.Count > 0)
            {
                int[] dims = session.OutputMetadata.Values.First().Dimensions;
                if (dims.Length >= 3 && dims[2] > 0)
                    expectedCount = dims[2];
            }

            if (characters.Count == 0 || (expectedCount > 0 && characters.Count + 2 != expectedCount))
            {
                characters.Clear();
                characters.AddRange(File.ReadLines(dictPath));
            }

            characters.Add(" ");
            characters.Insert(0, "blank");
            return characters;
        }

        private static List<string> SplitMetadataCharacters(string metadata)
        {
            var result = new List<string>();
            using var reader = new StringReader(metadata);
            while (reader.ReadLine() is { } line)
                result.Add(line);
            return result;
        }

        private static string ResolveModelDirectory(ModelFiles files)
        {
            string? envDir = Environment.GetEnvironmentVariable("IRECORD_OCR_MODEL_DIR");
            if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
                return Path.GetFullPath(envDir);

            string baseDir = AppContext.BaseDirectory;
            var candidates = new List<string>();
            void AddModelRoot(string rootDir)
            {
                // Current packages keep model files directly under models\; accept the
                // legacy models\ocr layout as well for old packages and repository builds.
                candidates.Add(Path.Combine(rootDir, "models"));
                candidates.Add(Path.Combine(rootDir, "models", ModelFolderName));
            }

            AddModelRoot(baseDir);
            AddModelRoot(Environment.CurrentDirectory);
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 10 && dir != null; i++)
            {
                AddModelRoot(dir.FullName);
                dir = dir.Parent;
            }

            foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(Path.Combine(candidate, files.Det)) &&
                    File.Exists(Path.Combine(candidate, files.Rec)) &&
                    File.Exists(Path.Combine(candidate, ClsModelFile)))
                    return Path.GetFullPath(candidate);
            }

            return Path.GetFullPath(candidates[0]);
        }

        private static string RequireModelFile(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
                throw new InvalidOperationException(Localization.Format("ocr_model_missing", path));
            return path;
        }
    }

    private sealed class OcrImage : IDisposable
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Bgr { get; }

        public OcrImage(int width, int height, byte[] bgr)
        {
            Width = width;
            Height = height;
            Bgr = bgr;
        }

        public static OcrImage FromBitmap(Bitmap source)
        {
            int width = source.Width;
            int height = source.Height;
            using var flattened = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(flattened))
            {
                g.Clear(Color.White);
                g.CompositingMode = CompositingMode.SourceOver;
                // Same-size draw; no high-quality resampling is needed here.
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(source, new Rectangle(0, 0, width, height),
                    0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }

            byte[] bgr = new byte[width * height * 3];
            var rect = new Rectangle(0, 0, width, height);
            var data = flattened.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] pixels = new byte[stride * height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                void ConvertRows(int yStart, int yEnd)
                {
                    for (int y = yStart; y < yEnd; y++)
                    {
                        int srcRow = y * stride;
                        int destRow = y * width * 3;
                        for (int x = 0; x < width; x++)
                        {
                            int src = srcRow + x * 4;
                            int dst = destRow + x * 3;
                            bgr[dst] = pixels[src];
                            bgr[dst + 1] = pixels[src + 1];
                            bgr[dst + 2] = pixels[src + 2];
                        }
                    }
                }

                if ((long)width * height >= 200_000)
                {
                    int rowsPerPart = Math.Max(1, height / Math.Min(Environment.ProcessorCount, 8));
                    var parts = new List<(int Start, int End)>();
                    for (int start = 0; start < height; start += rowsPerPart)
                        parts.Add((start, Math.Min(height, start + rowsPerPart)));
                    Parallel.ForEach(parts, part => ConvertRows(part.Start, part.End));
                }
                else
                {
                    ConvertRows(0, height);
                }
            }
            finally
            {
                flattened.UnlockBits(data);
            }
            return new OcrImage(width, height, bgr);
        }

        public OcrImage Resize(int newWidth, int newHeight)
        {
            if (newWidth == Width && newHeight == Height)
            {
                byte[] copy = new byte[Bgr.Length];
                Buffer.BlockCopy(Bgr, 0, copy, 0, copy.Length);
                return new OcrImage(newWidth, newHeight, copy);
            }

            byte[] dst = new byte[newWidth * newHeight * 3];
            double scaleX = Width / (double)newWidth;
            double scaleY = Height / (double)newHeight;

            int[] x0s = new int[newWidth];
            int[] x1s = new int[newWidth];
            double[] wxs = new double[newWidth];
            for (int x = 0; x < newWidth; x++)
            {
                double srcX = (x + 0.5) * scaleX - 0.5;
                int x0 = (int)Math.Floor(srcX);
                x1s[x] = Math.Clamp(x0 + 1, 0, Width - 1);
                x0s[x] = Math.Clamp(x0, 0, Width - 1);
                wxs[x] = Math.Clamp(srcX - Math.Floor(srcX), 0, 1);
            }

            void ResizeRow(int y)
            {
                double srcY = (y + 0.5) * scaleY - 0.5;
                int y0 = (int)Math.Floor(srcY);
                int y1 = Math.Clamp(y0 + 1, 0, Height - 1);
                y0 = Math.Clamp(y0, 0, Height - 1);
                double wy = Math.Clamp(srcY - Math.Floor(srcY), 0, 1);
                double oneMinusWy = 1 - wy;

                int dstRow = y * newWidth * 3;
                int row0 = y0 * Width * 3;
                int row1 = y1 * Width * 3;
                for (int x = 0; x < newWidth; x++)
                {
                    double wx = wxs[x];
                    double oneMinusWx = 1 - wx;
                    int p00 = row0 + x0s[x] * 3;
                    int p01 = row0 + x1s[x] * 3;
                    int p10 = row1 + x0s[x] * 3;
                    int p11 = row1 + x1s[x] * 3;
                    int d = dstRow + x * 3;
                    for (int c = 0; c < 3; c++)
                    {
                        double top = Bgr[p00 + c] * oneMinusWx + Bgr[p01 + c] * wx;
                        double bottom = Bgr[p10 + c] * oneMinusWx + Bgr[p11 + c] * wx;
                        dst[d + c] = (byte)Math.Clamp(
                            (int)Math.Round(top * oneMinusWy + bottom * wy), 0, 255);
                    }
                }
            }

            if ((long)newWidth * newHeight >= 65536)
                Parallel.For(0, newHeight, ResizeRow);
            else
                for (int y = 0; y < newHeight; y++)
                    ResizeRow(y);
            return new OcrImage(newWidth, newHeight, dst);
        }

        public OcrImage Crop(int x, int y, int width, int height)
        {
            byte[] dst = new byte[width * height * 3];
            int rowBytes = width * 3;
            for (int row = 0; row < height; row++)
            {
                int src = ((y + row) * Width + x) * 3;
                Buffer.BlockCopy(Bgr, src, dst, row * rowBytes, rowBytes);
            }
            return new OcrImage(width, height, dst);
        }

        public OcrImage PadVertical(int padding)
        {
            int newHeight = Height + padding * 2;
            byte[] dst = new byte[Width * newHeight * 3];
            int rowBytes = Width * 3;
            for (int y = 0; y < Height; y++)
            {
                Buffer.BlockCopy(Bgr, y * rowBytes, dst, (y + padding) * rowBytes, rowBytes);
            }
            return new OcrImage(Width, newHeight, dst);
        }

        public OcrImage Rotate90CounterClockwise()
        {
            int newWidth = Height;
            int newHeight = Width;
            byte[] dst = new byte[newWidth * newHeight * 3];
            for (int oy = 0; oy < newHeight; oy++)
            {
                for (int ox = 0; ox < newWidth; ox++)
                {
                    // numpy.rot90(img, 1): out[i, j] = in[j, w - 1 - i]
                    int srcX = Width - 1 - oy;
                    int srcY = ox;
                    int src = (srcY * Width + srcX) * 3;
                    int d = (oy * newWidth + ox) * 3;
                    dst[d] = Bgr[src];
                    dst[d + 1] = Bgr[src + 1];
                    dst[d + 2] = Bgr[src + 2];
                }
            }
            return new OcrImage(newWidth, newHeight, dst);
        }

        public OcrImage Rotate180()
        {
            byte[] dst = new byte[Bgr.Length];
            int pixelCount = Width * Height;
            for (int i = 0; i < pixelCount; i++)
            {
                int src = (pixelCount - 1 - i) * 3;
                int d = i * 3;
                dst[d] = Bgr[src];
                dst[d + 1] = Bgr[src + 1];
                dst[d + 2] = Bgr[src + 2];
            }
            return new OcrImage(Width, Height, dst);
        }

        public void Dispose()
        {
        }
    }
}

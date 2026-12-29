using System.Globalization;
using SkiaSharp;

namespace Folio.Core.Samples;

public sealed record SamplePage(string Name, byte[] JpegBytes);

/// <summary>
/// Draws three original demo pages at runtime — an invoice, a set of field notes and a kiosk receipt.
/// They let people try every editing and export tool before connecting a scanner.
/// </summary>
public static class SampleDocumentFactory
{
    public const int Width = 1240;
    public const int Height = 1754;
    public const int Dpi = 150;
    public const string SuggestedTitle = "Sample folio — Atelier Nord";

    private static readonly SKColor Ink = SKColor.Parse("#1D1A16");
    private static readonly SKColor InkSoft = SKColor.Parse("#4B453D");
    private static readonly SKColor Muted = SKColor.Parse("#877D6F");
    private static readonly SKColor Accent = SKColor.Parse("#E25732");
    private static readonly SKColor Paper = SKColor.Parse("#FBF8F2");
    private static readonly SKColor Cream = SKColor.Parse("#F6F0E4");
    private static readonly SKColor Line = SKColor.Parse("#DCD2C0");
    private static readonly SKColor Gold = SKColor.Parse("#F1C45B");
    private static readonly SKColor Blue = SKColor.Parse("#2F5F88");

    private static readonly SKTypeface Serif = GetTypeface("Georgia", bold: false, italic: false);
    private static readonly SKTypeface SerifBold = GetTypeface("Georgia", bold: true, italic: false);
    private static readonly SKTypeface SerifItalic = GetTypeface("Georgia", bold: false, italic: true);
    private static readonly SKTypeface Sans = GetTypeface("Segoe UI", bold: false, italic: false);
    private static readonly SKTypeface SansSemi = GetTypeface("Segoe UI Semibold", bold: true, italic: false);
    private static readonly SKTypeface Mono = GetTypeface("Consolas", bold: false, italic: false);
    private static readonly SKTypeface MonoBold = GetTypeface("Consolas", bold: true, italic: false);
    private static readonly SKTypeface Hand = GetTypeface("Segoe Print", bold: false, italic: false);

    public static IReadOnlyList<SamplePage> CreatePages() =>
    [
        new("Invoice 0042", RenderInvoice()),
        new("Field notes", RenderFieldNotes()),
        new("Kiosk receipt", RenderReceipt()),
    ];

    // ───────────────────────────── Page 1 · Invoice ─────────────────────────────

    private static byte[] RenderInvoice()
    {
        const float left = 96;
        const float right = 1144;
        var bitmap = NewBitmap(Paper);
        using var canvas = new SKCanvas(bitmap);

        // Bottom colour bar.
        FillRect(canvas, new SKRect(0, Height - 14, Width, Height), Accent);

        // Masthead.
        FillRounded(canvas, new SKRect(left, 88, left + 68, 156), 18, Ink);
        Text(canvas, "AN", left + 34, 132, SerifBold, 26, Paper, SKTextAlign.Center);
        Text(canvas, "ATELIER NORD", left + 90, 121, SerifBold, 34, Ink);
        Text(canvas, "Objects for considered rooms", left + 91, 150, Sans, 15, Muted);

        Spaced(canvas, "INVOICE", right, 106, SansSemi, 15, Accent, 3.2f, SKTextAlign.Right);
        Text(canvas, "No. 0042", right, 146, Serif, 30, Ink, SKTextAlign.Right);
        Text(canvas, "Issued 12 November 2026", right, 174, Sans, 15, Muted, SKTextAlign.Right);
        StrokeLine(canvas, left, 212, right, 212, Line, 1.5f);

        // Billing details.
        Spaced(canvas, "BILLED TO", left, 266, SansSemi, 12, Accent, 2.2f);
        Text(canvas, "Northwind Library", left, 304, SerifBold, 27, Ink);
        Text(canvas, "Attention: Reading Room team", left, 334, Sans, 16, InkSoft);
        Text(canvas, "14 Harbour Lane · Bergen", left, 360, Sans, 16, Muted);

        Spaced(canvas, "TERMS", 842, 266, SansSemi, 12, Accent, 2.2f);
        Text(canvas, "Due 26 November 2026", 842, 300, Sans, 16, InkSoft);
        Text(canvas, "Project · Reading Room", 842, 326, Sans, 16, Muted);
        Text(canvas, "Currency · EUR", 842, 352, Sans, 16, Muted);

        // Items table.
        float tableTop = 414;
        FillRounded(canvas, new SKRect(left, tableTop, right, tableTop + 50), 8, Ink);
        Spaced(canvas, "DESCRIPTION", left + 26, tableTop + 31, SansSemi, 12, Paper, 2f);
        Spaced(canvas, "QTY", 792, tableTop + 31, SansSemi, 12, Paper, 2f, SKTextAlign.Right);
        Spaced(canvas, "UNIT", 934, tableTop + 31, SansSemi, 12, Paper, 2f, SKTextAlign.Right);
        Spaced(canvas, "AMOUNT", right - 26, tableTop + 31, SansSemi, 12, Paper, 2f, SKTextAlign.Right);

        (string Name, string Detail, string Qty, string Unit, string Amount)[] rows =
        [
            ("Akari Oak Pendant", "Smoked oak · warm opal glass", "3", "240.00", "720.00"),
            ("Halo Linen Shade", "Oatmeal linen · 45 cm", "3", "68.00", "204.00"),
            ("Brass Reading Sconce", "Unlacquered brass · 18 cm", "4", "115.00", "460.00"),
            ("Cedar Shelf Plinth", "Solid cedar · 90 × 24 cm", "2", "96.00", "192.00"),
            ("Delivery & installation", "Reading Room, ground floor", "1", "180.00", "180.00"),
        ];

        float y = tableTop + 50;
        foreach (var row in rows)
        {
            float baseline = y + 40;
            Text(canvas, row.Name, left + 26, baseline, SansSemi, 19, Ink);
            Text(canvas, row.Detail, left + 26, baseline + 23, Sans, 14, Muted);
            Text(canvas, row.Qty, 792, baseline + 4, Sans, 18, InkSoft, SKTextAlign.Right);
            Text(canvas, row.Unit, 934, baseline + 4, Sans, 18, InkSoft, SKTextAlign.Right);
            Text(canvas, row.Amount, right - 26, baseline + 4, SansSemi, 18, Ink, SKTextAlign.Right);
            StrokeLine(canvas, left, y + 70, right, y + 70, SKColor.Parse("#E7DFD1"), 1f);
            y += 72;
        }

        // Totals.
        float totalX = 748;
        float totalLabel = 700;
        Text(canvas, "Subtotal", totalLabel, 888, Sans, 17, InkSoft);
        Text(canvas, "€1,576.00", right - 26, 888, SansSemi, 17, Ink, SKTextAlign.Right);
        Text(canvas, "Tax (8%)", totalLabel, 922, Sans, 17, InkSoft);
        Text(canvas, "€126.08", right - 26, 922, SansSemi, 17, Ink, SKTextAlign.Right);
        StrokeLine(canvas, totalLabel, 944, right - 26, 944, Line, 1.3f);
        FillRounded(canvas, new SKRect(totalX - 22, 964, right, 1038), 14, Ink);
        Spaced(canvas, "TOTAL DUE", totalX + 8, 1008, SansSemi, 13, Paper, 2.2f);
        Text(canvas, "€1,702.08", right - 24, 1011, SerifBold, 27, Paper, SKTextAlign.Right);

        // Payment note.
        Spaced(canvas, "PAYMENT", left, 892, SansSemi, 12, Accent, 2.2f);
        float noteBottom = Wrapped(canvas,
            "Bank transfer within 14 days, please quote invoice 0042. Pieces remain wrapped until the Reading Room is ready for install.",
            left, 924, 440, 27, Sans, 16, InkSoft);
        Text(canvas, "hello@ateliernord.example", left, noteBottom + 36, SansSemi, 16, Ink);
        Text(canvas, "ateliernord.example · +47 55 00 42 42", left, noteBottom + 60, Sans, 15, Muted);

        // Paid stamp, tilted like a real rubber stamp.
        canvas.Save();
        canvas.Translate(976, 1170);
        canvas.RotateDegrees(-8f);
        using (var stampPaint = new SKPaint { Color = Accent.WithAlpha(215), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4.5f })
        {
            canvas.DrawRoundRect(new SKRect(-112, -46, 112, 46), 16, 16, stampPaint);
        }

        Spaced(canvas, "PAID", 0, 10, SerifBold, 31, Accent.WithAlpha(225), 2.5f, SKTextAlign.Center);
        Spaced(canvas, "26 NOV 2026", 0, 31, SansSemi, 10, Accent.WithAlpha(215), 1.8f, SKTextAlign.Center);
        canvas.Restore();

        // Footer.
        StrokeLine(canvas, left, 1588, right, 1588, Line, 1.2f);
        Text(canvas, "Thank you for choosing pieces made to stay.", left, 1640, SerifItalic, 23, Ink);
        Spaced(canvas, "ATELIER NORD · ORG 928 441 062", right, 1638, SansSemi, 11, Muted, 1.7f, SKTextAlign.Right);
        Text(canvas, "Page 1 of 1", right, 1662, Sans, 12, Muted, SKTextAlign.Right);

        return EncodeJpeg(bitmap, 94);
    }

    // ───────────────────────────── Page 2 · Field notes ─────────────────────────────

    private static byte[] RenderFieldNotes()
    {
        const float left = 160;
        const float right = 1090;
        var bitmap = NewBitmap(Cream);
        using var canvas = new SKCanvas(bitmap);

        // Ruled notebook lines.
        for (float ruled = 292; ruled < 1660; ruled += 46)
        {
            StrokeLine(canvas, 132, ruled, 1150, ruled, SKColor.Parse("#EDE4D4"), 1f);
        }

        // Margin rule and punched holes.
        FillRect(canvas, new SKRect(112, 92, 115, 1650), SKColor.Parse("#E25732").WithAlpha(170));
        foreach (float holeY in new[] { 360f, 780f, 1200f })
        {
            using var holeFill = new SKPaint { Color = SKColor.Parse("#EAE1D2"), IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawCircle(58, holeY, 13, holeFill);
            using var holeStroke = new SKPaint { Color = SKColor.Parse("#CFC4B2"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
            canvas.DrawCircle(58, holeY, 13, holeStroke);
        }

        Spaced(canvas, "FIELD NOTES · 02", right, 122, SansSemi, 12, Muted, 2.2f, SKTextAlign.Right);
        Text(canvas, "Field Notes", left, 208, SerifBold, 62, Ink);
        Text(canvas, "Northwind Library · Reading Room refresh", left, 250, Sans, 20, Muted);
        Spaced(canvas, "STUDIO LINDQVIST · 18 NOV 2026", left, 286, SansSemi, 11, Accent, 2f);

        // 01 — brief.
        Spaced(canvas, "01 — THE BRIEF", left, 354, SansSemi, 12, Accent, 2.2f);
        float briefEnd = Wrapped(canvas,
            "The Reading Room should feel like a deep breath: quiet materials, warm light, and places to pause. We are refreshing the main table, two window seats and the periodical wall without losing the room's original character.",
            left, 392, 880, 33, Sans, 18, InkSoft);

        // Highlighter swash + pull quote.
        float quoteY = briefEnd + 88;
        FillRounded(canvas, new SKRect(left - 12, quoteY - 39, left + 680, quoteY + 11), 12, SKColor.Parse("#F5DF9B").WithAlpha(220));
        Text(canvas, "Every addition should earn its place.", left, quoteY, SerifItalic, 28, Ink);
        Text(canvas, "Design principle no. 3", left + 706, quoteY, Sans, 15, Muted);

        // 02 — palette & light.
        float section2 = quoteY + 92;
        Spaced(canvas, "02 — PALETTE & LIGHT", left, section2, SansSemi, 12, Accent, 2.2f);

        (string Name, string Use, string Hex)[] swatches =
        [
            ("Smoked oak", "Tables & shelving", "#C9B08C"),
            ("Sage linen", "Window seats", "#A9B7A2"),
            ("Warm brass", "Pendants & pulls", "#D8A65C"),
        ];
        float swatchY = section2 + 30;
        for (int i = 0; i < swatches.Length; i++)
        {
            float x = left + i * 236;
            using var swatchPaint = new SKPaint { Color = SKColor.Parse(swatches[i].Hex), IsAntialias = true };
            canvas.DrawRoundRect(new SKRect(x, swatchY, x + 206, swatchY + 104), 14, 14, swatchPaint);
            using var swatchLine = new SKPaint { Color = Ink.WithAlpha(22), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f };
            canvas.DrawRoundRect(new SKRect(x, swatchY, x + 206, swatchY + 104), 14, 14, swatchLine);
            Text(canvas, swatches[i].Name, x, swatchY + 138, SansSemi, 17, Ink);
            Text(canvas, swatches[i].Use, x, swatchY + 161, Sans, 14, Muted);
        }

        // Pendant sketch + handwritten margin note.
        DrawPendantSketch(canvas, 942, section2 + 20);
        canvas.Save();
        canvas.Translate(936, section2 + 268);
        canvas.RotateDegrees(-2.5f);
        Text(canvas, "Three pendants,", 0, 0, Hand, 21, Blue);
        Text(canvas, "staggered drops.", 0, 30, Hand, 21, Blue);
        StrokeLine(canvas, 168, 40, 250, 6, Blue.WithAlpha(170), 2.2f);
        StrokeLine(canvas, 250, 6, 236, 20, Blue.WithAlpha(170), 2.2f);
        StrokeLine(canvas, 250, 6, 244, 24, Blue.WithAlpha(170), 2.2f);
        canvas.Restore();

        // 03 — next steps.
        float section3 = swatchY + 330;
        Spaced(canvas, "03 — NEXT STEPS", left, section3, SansSemi, 12, Accent, 2.2f);

        (string Task, string Owner, bool Done)[] steps =
        [
            ("Confirm oak finish samples", "Mara · 18 Nov", true),
            ("Measure window seat recess", "Jonas · 21 Nov", false),
            ("Approve pendant drop lengths", "Mara · 25 Nov", false),
            ("Schedule install window", "Team · w/c 1 Dec", false),
        ];
        float stepY = section3 + 44;
        foreach (var step in steps)
        {
            using var box = new SKPaint { Color = InkSoft, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f };
            canvas.DrawRoundRect(new SKRect(left, stepY - 17, left + 24, stepY + 7), 5, 5, box);
            if (step.Done)
            {
                using var check = new SKPaint { Color = Accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                using var path = new SKPath();
                path.MoveTo(left + 4, stepY - 5);
                path.LineTo(left + 11, stepY + 2);
                path.LineTo(left + 23, stepY - 15);
                canvas.DrawPath(path, check);
            }

            Text(canvas, step.Task, left + 44, stepY, step.Done ? Sans : SansSemi, 19, step.Done ? Muted : Ink);
            Text(canvas, step.Owner, right, stepY, Sans, 15, Muted, SKTextAlign.Right);
            StrokeLine(canvas, left + 44, stepY + 16, right, stepY + 16, SKColor.Parse("#E3D8C5"), 1f);
            stepY += 50;
        }

        // Handwritten signature.
        canvas.Save();
        canvas.Translate(812, 1608);
        canvas.RotateDegrees(-3f);
        Text(canvas, "Mara Lindqvist", 0, 0, Hand, 31, Blue);
        StrokeLine(canvas, -4, 16, 216, 8, Blue.WithAlpha(180), 2f);
        canvas.Restore();
        Text(canvas, "Studio Lindqvist · interior architecture", right, 1650, Sans, 13, Muted, SKTextAlign.Right);

        return EncodeJpeg(bitmap, 94);
    }

    private static void DrawPendantSketch(SKCanvas canvas, float x, float y)
    {
        using var line = new SKPaint { Color = Blue, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var soft = new SKPaint { Color = Blue.WithAlpha(110), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round };

        // Ceiling line.
        StrokeLine(canvas, x - 36, y, x + 114, y, Blue.WithAlpha(130), 2f);

        // Longer drop.
        canvas.DrawLine(x + 18, y, x + 18, y + 84, line);
        using (var shade = new SKPath())
        {
            shade.MoveTo(x - 8, y + 112);
            shade.QuadTo(x + 18, y + 72, x + 44, y + 112);
            shade.Close();
            canvas.DrawPath(shade, line);
        }

        // Shorter drops.
        canvas.DrawLine(x - 18, y, x - 18, y + 128, soft);
        using (var shade2 = new SKPath())
        {
            shade2.MoveTo(x - 38, y + 148);
            shade2.QuadTo(x - 18, y + 116, x + 2, y + 148);
            shade2.Close();
            canvas.DrawPath(shade2, soft);
        }

        canvas.DrawLine(x + 62, y, x + 62, y + 154, soft);
        using (var shade3 = new SKPath())
        {
            shade3.MoveTo(x + 43, y + 172);
            shade3.QuadTo(x + 62, y + 144, x + 81, y + 172);
            shade3.Close();
            canvas.DrawPath(shade3, soft);
        }

        // Light ticks.
        foreach (var (dx, dy) in new[] { (-18f, 174f), (18f, 138f), (62f, 198f) })
        {
            canvas.DrawLine(x + dx, y + dy, x + dx + 6, y + dy + 11, soft);
            canvas.DrawLine(x + dx + 10, y + dy - 2, x + dx + 21, y + dy + 4, soft);
        }
    }

    // ───────────────────────────── Page 3 · Kiosk receipt ─────────────────────────────

    private static byte[] RenderReceipt()
    {
        var bitmap = NewBitmap(SKColor.Parse("#EAE2D5"));
        using var canvas = new SKCanvas(bitmap);

        // Dotted desk surface.
        using (var dot = new SKPaint { Color = SKColor.Parse("#DCD1BF"), IsAntialias = true })
        {
            for (float dy = 34; dy < Height; dy += 46)
            {
                for (float dx = 34; dx < Width; dx += 46)
                {
                    canvas.DrawCircle(dx, dy, 2.2f, dot);
                }
            }
        }

        // Warm corner shapes for depth.
        using (var corner = new SKPaint { Color = SKColor.Parse("#E1D5C2"), IsAntialias = true })
        {
            canvas.DrawCircle(1150, 120, 210, corner);
            canvas.DrawCircle(70, 1620, 250, corner);
        }

        const float receiptLeft = -300;
        const float receiptTop = -600;
        const float receiptWidth = 600;
        const float receiptBottom = 460;

        canvas.Save();
        canvas.Translate(626, 872);
        canvas.RotateDegrees(-3.2f);

        using (var receiptPath = BuildReceiptPath(receiptLeft, receiptTop, receiptWidth, receiptBottom, 16f))
        {
            // Soft shadow.
            canvas.Save();
            canvas.Translate(12, 18);
            using (var shadow = new SKPaint { Color = SKColor.Parse("#3B2A1A").WithAlpha(38), IsAntialias = true })
            {
                canvas.DrawPath(receiptPath, shadow);
            }

            canvas.Restore();

            using var paper = new SKPaint { Color = SKColor.Parse("#FFFDF9"), IsAntialias = true };
            canvas.DrawPath(receiptPath, paper);
        }

        const float textLeft = -262;
        const float textRight = 262;

        Spaced(canvas, "CORNER KIOSK", 0, -522, SerifBold, 38, Ink, 2.2f, SKTextAlign.Center);
        Spaced(canvas, "COFFEE · BREAD · GOOD MORNING", 0, -489, SansSemi, 11, Muted, 2.2f, SKTextAlign.Center);
        DashedLine(canvas, textLeft, -450, textRight, SKColor.Parse("#CFC5B5"));

        Text(canvas, "Order #0417", textLeft, -410, MonoBold, 17, Ink);
        Text(canvas, "Table 06", textRight, -410, Mono, 17, InkSoft, SKTextAlign.Right);
        Text(canvas, "28 Nov 2026 · 09:42", textLeft, -378, Mono, 16, Muted);
        Text(canvas, "Barista · Sam", textRight, -378, Mono, 16, Muted, SKTextAlign.Right);
        DashedLine(canvas, textLeft, -344, textRight, SKColor.Parse("#CFC5B5"));

        Spaced(canvas, "ITEM", textLeft, -306, SansSemi, 11, Muted, 1.8f);
        Spaced(canvas, "QTY", 126, -306, SansSemi, 11, Muted, 1.8f, SKTextAlign.Right);
        Spaced(canvas, "AMOUNT", textRight, -306, SansSemi, 11, Muted, 1.8f, SKTextAlign.Right);

        (string Item, string Qty, string Amount)[] items =
        [
            ("Flat white · oat", "1", "4.80"),
            ("Filter coffee", "1", "3.20"),
            ("Cardamom bun", "2", "7.60"),
            ("Seeded sourdough", "1", "6.50"),
            ("Olive oil loaf", "1", "8.00"),
        ];
        float rowY = -260;
        foreach (var item in items)
        {
            Text(canvas, item.Item, textLeft, rowY, Mono, 18, Ink);
            Text(canvas, item.Qty, 126, rowY, Mono, 18, InkSoft, SKTextAlign.Right);
            Text(canvas, item.Amount, textRight, rowY, Mono, 18, Ink, SKTextAlign.Right);
            rowY += 42;
        }

        DashedLine(canvas, textLeft, -52, textRight, SKColor.Parse("#CFC5B5"));

        Text(canvas, "Subtotal", 20, -14, Mono, 17, InkSoft, SKTextAlign.Right);
        Text(canvas, "30.10", textRight, -14, Mono, 17, Ink, SKTextAlign.Right);
        Text(canvas, "Takeaway cup", 20, 22, Mono, 17, InkSoft, SKTextAlign.Right);
        Text(canvas, "0.40", textRight, 22, Mono, 17, Ink, SKTextAlign.Right);
        StrokeLine(canvas, 36, 42, textRight, 42, Ink, 1.5f);
        Spaced(canvas, "TOTAL", textLeft, 86, SansSemi, 16, Ink, 2f);
        Text(canvas, "€30.50", textRight, 90, SerifBold, 29, Ink, SKTextAlign.Right);
        DashedLine(canvas, textLeft, 118, textRight, SKColor.Parse("#CFC5B5"));

        Spaced(canvas, "PAID WITH CARD · · · · 4417", 0, 156, SansSemi, 13, InkSoft, 1.5f, SKTextAlign.Center);
        Spaced(canvas, "THANK YOU — SEE YOU TOMORROW", 0, 192, SansSemi, 12, Accent, 1.8f, SKTextAlign.Center);

        // Barcode.
        int[] pattern = [2, 1, 3, 1, 1, 2, 4, 1, 2, 2, 1, 3, 1, 1, 2, 1, 3, 2, 1, 1, 4, 1, 2, 1, 2, 3, 1, 1, 2, 2, 1, 3, 1, 2, 1, 1, 4, 2, 1, 2, 1, 3, 1, 2];
        float barX = -178;
        float barTop = 236;
        float barBottom = 336;
        using (var bar = new SKPaint { Color = Ink, IsAntialias = true })
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                float barWidth = pattern[i] * 1.35f;
                if (i % 2 == 0)
                {
                    canvas.DrawRect(new SKRect(barX, barTop, barX + barWidth, barBottom), bar);
                }

                barX += barWidth + 2.3f;
            }
        }

        Spaced(canvas, "0417 1128 2026", 0, 368, Mono, 15, Muted, 3f, SKTextAlign.Center);
        canvas.Restore();

        return EncodeJpeg(bitmap, 94);
    }

    private static SKPath BuildReceiptPath(float left, float top, float width, float bottom, float radius)
    {
        float right = left + width;
        float toothHeight = 9f;
        float toothWidth = 20f;
        var path = new SKPath();
        path.MoveTo(left, top + radius);
        path.QuadTo(left, top, left + radius, top);
        path.LineTo(right - radius, top);
        path.QuadTo(right, top, right, top + radius);
        path.LineTo(right, bottom - toothHeight);

        bool down = true;
        for (float x = right; x > left + 0.5f; x -= toothWidth)
        {
            float nextX = Math.Max(left, x - toothWidth);
            path.LineTo(nextX, bottom - (down ? 0 : toothHeight));
            down = !down;
        }

        path.LineTo(left, bottom - toothHeight);
        path.Close();
        return path;
    }

    // ───────────────────────────── Drawing helpers ─────────────────────────────

    private static SKBitmap NewBitmap(SKColor background)
    {
        var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background);
        return bitmap;
    }

    private static byte[] EncodeJpeg(SKBitmap bitmap, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        bitmap.Dispose();
        return data?.ToArray() ?? throw new InvalidOperationException("Could not encode the sample page.");
    }

    private static SKTypeface GetTypeface(string family, bool bold, bool italic) =>
        SKTypeface.FromFamilyName(
            family,
            new SKFontStyle(
                bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright))
        ?? SKTypeface.Default;

    private static void Text(SKCanvas canvas, string text, float x, float y, SKTypeface typeface, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        using var font = CreateFont(typeface, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, y, align, font, paint);
    }

    private static float Measure(string text, SKTypeface typeface, float size)
    {
        using var font = CreateFont(typeface, size);
        return font.MeasureText(text);
    }

    private static SKFont CreateFont(SKTypeface typeface, float size) => new(typeface, size)
    {
        Edging = SKFontEdging.Antialias,
        Subpixel = true,
    };

    private static void Spaced(SKCanvas canvas, string text, float x, float y, SKTypeface typeface, float size, SKColor color, float spacing, SKTextAlign align = SKTextAlign.Left)
    {
        using var font = CreateFont(typeface, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        float[] widths = new float[text.Length];
        float total = 0;
        for (int i = 0; i < text.Length; i++)
        {
            widths[i] = font.MeasureText(text[i].ToString());
            total += widths[i];
        }

        total += spacing * Math.Max(0, text.Length - 1);
        float cursor = align switch
        {
            SKTextAlign.Right => x - total,
            SKTextAlign.Center => x - total / 2f,
            _ => x,
        };

        for (int i = 0; i < text.Length; i++)
        {
            canvas.DrawText(text[i].ToString(), cursor, y, SKTextAlign.Left, font, paint);
            cursor += widths[i] + spacing;
        }
    }

    private static float Wrapped(SKCanvas canvas, string text, float x, float y, float maxWidth, float lineHeight, SKTypeface typeface, float size, SKColor color)
    {
        using var font = CreateFont(typeface, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string line = string.Empty;
        float baseline = y;

        foreach (string word in words)
        {
            string candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(candidate) > maxWidth)
            {
                canvas.DrawText(line, x, baseline, SKTextAlign.Left, font, paint);
                baseline += lineHeight;
                line = word;
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0)
        {
            canvas.DrawText(line, x, baseline, SKTextAlign.Left, font, paint);
        }

        return baseline;
    }

    private static void FillRect(SKCanvas canvas, SKRect rect, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawRect(rect, paint);
    }

    private static void FillRounded(SKCanvas canvas, SKRect rect, float radius, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    private static void StrokeLine(SKCanvas canvas, float x1, float y1, float x2, float y2, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round };
        canvas.DrawLine(x1, y1, x2, y2, paint);
    }

    private static void DashedLine(SKCanvas canvas, float x1, float y, float x2, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, PathEffect = SKPathEffect.CreateDash([6f, 6f], 0) };
        canvas.DrawLine(x1, y, x2, y, paint);
    }
}

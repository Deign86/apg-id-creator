// Drawing the card.
//
// Core says what is on the card and in what order (CardDrawing.Front). This
// writes that list down as JSON and browser.js draws it on a canvas, at
// screen size for the preview and at 300 DPI for the PDF, so what is on
// screen is what prints.

using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using IdMaker.Core;

namespace IdMaker.Web.Platform;

/// <summary>Measures text with the real card fonts.</summary>
[SupportedOSPlatform("browser")]
public sealed class CanvasMeasurer : ITextMeasurer
{
    private readonly Dictionary<(CardFont, double, string), double> _widths = new();
    private readonly Dictionary<(CardFont, double, string, bool), double> _ink = new();

    private double WordWidth(CardFont font, double px, string word)
    {
        var key = (font, px, word);
        if (!_widths.TryGetValue(key, out var w)) _widths[key] = w = Browser.WordWidth(font.ToString(), px, word);
        return w;
    }

    // A word at a time with a plain space between, as on every card already printed: letters are
    // tucked together inside a word, but never across a space (CardRenderer.cs in the Windows app).
    public double Width(CardFont font, double px, string text)
    {
        var words = text.Split(' ');
        return (words.Length - 1) * WordWidth(font, px, " ") + words.Where(w => w.Length > 0).Sum(w => WordWidth(font, px, w));
    }

    // Rounded up to whole pixels, which the cards already printed were laid out from.
    private double Ink(CardFont font, double px, string sample, bool above)
    {
        var key = (font, px, sample, above);
        if (!_ink.TryGetValue(key, out var ink))
            _ink[key] = ink = Math.Max(0, Math.Ceiling((above ? Browser.InkAbove(font.ToString(), px, sample) : Browser.InkBelow(font.ToString(), px, sample)) - 1e-6));
        return ink;
    }

    public double CapHeight(CardFont font, double px) => Ink(font, px, "H", above: true);
    public double Descent(CardFont font, double px, bool uppercase) => Ink(font, px, uppercase ? "Q," : "gjpqy", above: false);
}

[SupportedOSPlatform("browser")]
public sealed class CanvasRenderer
{
    private const string CardInk = "#FFFFFF";           // what the card prints it in; the paper under it is dark here
    private readonly CanvasMeasurer _measurer;
    // pictures already handed to the canvas, by the object they came from; one nobody holds any more is dropped there too
    private readonly List<(WeakReference<object> Of, int Id)> _handed = new();
    private int _lastId;

    public CanvasRenderer(CanvasMeasurer measurer) { _measurer = measurer; }

    private int Handed(object of, Func<(int W, int H, byte[] Rgba)> pixels)
    {
        foreach (var (held, had) in _handed) if (held.TryGetTarget(out var o) && ReferenceEquals(o, of)) return had;
        foreach (var (_, gone) in _handed.Where(h => !h.Of.TryGetTarget(out _)).ToList()) Browser.DropPicture(gone);
        _handed.RemoveAll(h => !h.Of.TryGetTarget(out _));
        var (w, h, rgba) = pixels();
        Browser.PutPicture(++_lastId, w, h, rgba);
        _handed.Add((new WeakReference<object>(of), _lastId));
        return _lastId;
    }

    /// <summary>Let go of everything handed over: after a batch, whose photos are not wanted again.</summary>
    public void LetGo()
    {
        foreach (var (_, id) in _handed) Browser.DropPicture(id);
        _handed.Clear();
    }

    private static JsonArray Polygon(IReadOnlyList<PointMm> points) => new(points.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());

    private static byte[] Tinted(ScannedSignature scan, string color)
    {
        var (r, g, b) = (Convert.ToByte(color[1..3], 16), Convert.ToByte(color[3..5], 16), Convert.ToByte(color[5..7], 16));
        var data = new byte[scan.Alpha.Length * 4];
        for (var i = 0; i < scan.Alpha.Length; i++) (data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (r, g, b, scan.Alpha[i]);
        return data;
    }

    /// <summary>Nine numbers a segment, as browser.js reads them; a dot has its width negative.</summary>
    public static JsonArray Segments(IReadOnlyList<InkSegment> segments)
    {
        var numbers = new JsonArray();
        foreach (var s in segments)
            foreach (var n in new[] { s.X1, s.Y1, s.C1X, s.C1Y, s.C2X, s.C2Y, s.X2, s.Y2, s.Dot ? -s.Width : s.Width }) numbers.Add(n);
        return numbers;
    }

    private JsonObject Op(DrawOp op) => op switch
    {
        ArtworkOp a => new() { ["t"] = "art", ["clip"] = a.Clip is null ? null : new JsonArray(a.Clip.Select(p => (JsonNode)Polygon(p)).ToArray()) },
        PhotoOp p => new()
        {
            ["t"] = "photo", ["picture"] = Handed(p.Image, () => (p.Image.Width, p.Image.Height, p.Image.Data)),
            ["x"] = p.X, ["y"] = p.Y, ["w"] = p.W, ["h"] = p.H, ["clip"] = Polygon(p.Clip),
            ["fades"] = p.Fades, ["fadeFrom"] = p.FadeFrom, ["fadeTo"] = p.FadeTo,
        },
        WordOp w => new() { ["t"] = "word", ["font"] = w.Font.ToString(), ["px"] = w.Px, ["word"] = w.Word, ["x"] = w.X, ["y"] = w.Baseline, ["color"] = w.Color },
        InkOp i => new() { ["t"] = "ink", ["ox"] = i.Ox, ["oy"] = i.Oy, ["scale"] = i.Scale, ["widthScale"] = i.WidthScale, ["color"] = i.Color, ["segments"] = Segments(i.Segments) },
        ScanOp s => new()
        {
            ["t"] = "scan", ["picture"] = Handed(s.Scan, () => (s.Scan.Width, s.Scan.Height, Tinted(s.Scan, s.Color))),
            ["x"] = s.X, ["y"] = s.Y, ["w"] = s.W, ["h"] = s.H,
        },
        QrOp q => new()
        {
            ["t"] = "qr", ["background"] = q.Background, ["x"] = q.X, ["y"] = q.Y, ["side"] = q.Side, ["color"] = q.Color,
            ["left"] = q.Left, ["top"] = q.Top, ["module"] = q.ModuleMm,
            ["runs"] = new JsonArray(q.Runs.Select(r => (JsonNode)new JsonArray(r.Row, r.Start, r.End)).ToArray()),
        },
        _ => throw new InvalidOperationException($"Nothing here draws a {op.GetType().Name}."),
    };

    public JsonObject Front(CardGeometry geo, CardData? data, double ppm)
    {
        var (w, h) = CardConfig.CardSizePx(ppm);
        return new() { ["t"] = "front", ["w"] = w, ["h"] = h, ["ppm"] = ppm, ["ops"] = new JsonArray(CardDrawing.Front(_measurer, geo, data, ppm).Select(o => (JsonNode)Op(o)).ToArray()) };
    }

    public static JsonObject Back(double ppm, bool upsideDown)
    {
        var (w, h) = CardConfig.CardSizePx(ppm);
        return new() { ["t"] = "back", ["w"] = w, ["h"] = h, ["upsideDown"] = upsideDown };
    }

    /// <summary>A scanned signature on white paper, to look at.</summary>
    public JsonObject Proof(ScannedSignature scan) =>
        new() { ["t"] = "proof", ["w"] = scan.Width, ["h"] = scan.Height, ["picture"] = Handed(scan, () => (scan.Width, scan.Height, Tinted(scan, CardInk))) };

    public JsonObject Sheet(CardGeometry geo, SheetPlan plan, IReadOnlyList<CardData> entries, SheetPage page, bool backUpsideDown, double ppm)
    {
        // copies of a card are the same CardData: each is written down, and drawn, once
        var fronts = new List<CardData>();
        var slots = new JsonArray();
        foreach (var slot in page.Slots)
        {
            JsonNode side = "back";
            if (!slot.Back)
            {
                var at = fronts.FindIndex(f => ReferenceEquals(f, entries[slot.Entry]));
                if (at < 0) { at = fronts.Count; fronts.Add(entries[slot.Entry]); }
                side = at;
            }
            slots.Add(new JsonObject
            {
                ["side"] = side, ["x"] = slot.X, ["y"] = slot.Y,
                ["marks"] = new JsonArray(Sheets.CropMarks(slot.X, slot.Y, plan.CardW, plan.CardH).Select(m => (JsonNode)new JsonArray(m.X1, m.Y1, m.X2, m.Y2)).ToArray()),
            });
        }
        return new()
        {
            ["t"] = "sheet", ["ppm"] = ppm, ["turned"] = plan.Turned, ["cardW"] = plan.CardW,
            ["w"] = (int)Math.Round(plan.PageWidthMm * ppm, MidpointRounding.AwayFromZero), ["h"] = (int)Math.Round(plan.PageHeightMm * ppm, MidpointRounding.AwayFromZero),
            ["uprightW"] = CardConfig.CardWidthMm, ["uprightH"] = CardConfig.CardHeightMm,
            ["fronts"] = new JsonArray(fronts.Select(f => (JsonNode)Front(geo, f, ppm)).ToArray()), ["back"] = Back(ppm, backUpsideDown), ["slots"] = slots,
        };
    }

    /* ---- pages of a PDF, each drawn when the writer asks for it ------ */

    private static PdfPage Page(JsonObject job, double widthMm, double heightMm)
    {
        // SAFETY: every job here is one of the three above, and each carries its whole-number size.
        int w = (int)job["w"]!, h = (int)job["h"]!;
        try { return new PdfPage(w, h, Browser.Rgb(job.ToJsonString()), widthMm, heightMm); }
        // PrintFiles.Write tells the operator what an InvalidOperationException from a page means
        catch (System.Runtime.InteropServices.JavaScript.JSException e) { throw new InvalidOperationException(e.Message, e); }
    }

    public List<Func<PdfPage>> SheetPages(CardGeometry geo, SheetPlan plan, IReadOnlyList<CardData> entries, IReadOnlyList<SheetPage> pages, bool backUpsideDown) =>
        pages.Select(page => (Func<PdfPage>)(() =>
            Page(Sheet(geo, plan, entries, page, backUpsideDown, CardConfig.PrintPxPerMm), plan.PageWidthMm, plan.PageHeightMm))).ToList();

    /// <summary>One card per page, front then back, each page the size of the card.</summary>
    public List<Func<PdfPage>> CardPages(CardGeometry geo, IReadOnlyList<CardData> entries, bool rotateBack) =>
        entries.SelectMany(data => new Func<PdfPage>[]
        {
            () => Page(Front(geo, data, CardConfig.PrintPxPerMm), CardConfig.CardWidthMm, CardConfig.CardHeightMm),
            () => Page(Back(CardConfig.PrintPxPerMm, rotateBack), CardConfig.CardWidthMm, CardConfig.CardHeightMm),
        }).ToList();
}

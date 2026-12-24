// "Signature size on the card": a signature is fitted into its box without
// stretching, and a scan with tall loops fits by its height and comes out
// small, so on the signature step it can be made bigger or smaller. These
// hold where it may go (never over the job title, never onto the employee
// number, never off the card), that 100 % is the fit exactly, and how the
// size is kept, reset and shown. Release 1.21.1 of the web app does the same
// (test/signature-size.mjs on release/1.21).

using IdMaker.Core;

namespace IdMaker.Tests;

public class SignatureSizeTests
{
    private static readonly FakeMeasurer Measurer = new();
    private const double Ppm = 300 / 25.4;
    private static readonly ScreenInput Windows = new(HostPlatform.Windows) { Loaded = true };

    private static ScannedSignature Scan(int w, int h, string name = "sign.png") => new(w, h, new byte[w * h], name);

    private static ScanOp DrawnScan(CardData card) =>
        Assert.Single(CardDrawing.Front(Measurer, CardGeometry.BuiltIn, card, Ppm).OfType<ScanOp>());

    private static CardData Card(Signature signature, double size) =>
        new("Ana S. Reyes", "HR Associate", 2026, 124, null, null, signature, size);

    [Fact]
    public void At_100_percent_the_signature_is_where_it_always_was()
    {
        var spec = CardConfig.Signature;
        foreach (var (w, h) in new[] { (200, 50), (600, 300), (900, 120), (40, 200), (1, 1) })
        {
            Assert.Equal(SignatureInk.FitInto(spec, 3, 7, w, h), SignatureInk.Place(spec, 3, 7, w, h, 1));
            var scan = Scan(w, h);
            Assert.Equal(DrawnScan(Card(scan, 1)), DrawnScan(new CardData("Ana S. Reyes", "HR Associate", 2026, 124, null, null, scan)));
        }
    }

    [Fact]
    public void Any_size_of_any_signature_stays_off_the_title_the_number_and_the_card_edge()
    {
        var spec = CardConfig.Signature;
        var pad = spec.StrokeMm / 2;
        var titleBottom = CardConfig.TitleText.Box.Y + CardConfig.TitleText.Box.H;
        var numberTop = CardConfig.EmployeeNoText.Box.Y;
        var rng = new Random(20261126);
        for (var i = 0; i < 2000; i++)
        {
            double inkW = 1 + rng.NextDouble() * 1500, inkH = 1 + rng.NextDouble() * 600;
            var size = rng.NextDouble() * 3;
            var at = SignatureInk.Place(spec, 0, 0, inkW, inkH, size);
            double w = inkW * at.Scale, h = inkH * at.Scale;
            var says = $"ink {inkW:0.#} × {inkH:0.#} at {size:0.##}";

            // centred across the box, and never above its top, where the job title is
            Assert.True(Math.Abs(at.Left + w / 2 - (spec.Box.X + spec.Box.W / 2)) < 1e-9, says);
            Assert.True(at.Top >= spec.Box.Y + pad - 1e-9 && at.Top >= titleBottom, says);
            // no further than the room it is given, which is clear of the number and inside the card
            Assert.True(at.Left >= spec.Box.X - spec.GrowSideMm + pad - 1e-9, says);
            Assert.True(at.Left + w <= spec.Box.X + spec.Box.W + spec.GrowSideMm - pad + 1e-9, says);
            Assert.True(at.Top + h <= spec.Box.Y + spec.Box.H + spec.GrowBelowMm - pad + 1e-9, says);
            Assert.True(at.Top + h + pad <= numberTop, says);
            Assert.True(at.Left - pad >= 0 && at.Left + w + pad <= CardConfig.CardWidthMm, says);
            // and never smaller than half the fit
            var fit = SignatureInk.FitInto(spec, 0, 0, inkW, inkH).Scale;
            Assert.True(at.Scale >= fit * spec.SizeMin - 1e-12, says);
            Assert.True(SignatureInk.Largest(spec, inkW, inkH) >= 1, says);
        }
    }

    [Fact]
    public void A_scan_with_tall_loops_can_be_made_half_as_big_again_and_a_wide_one_only_a_little()
    {
        var spec = CardConfig.Signature;
        var tall = SignatureInk.Largest(spec, 600, 300);
        Assert.InRange(tall, 1.5, 1.56);                 // until it reaches the gap above the number
        var wide = SignatureInk.Largest(spec, 960, 300);
        Assert.InRange(wide, 1.1, 1.2);                  // until it reaches the room either side

        // drawn bigger, both ways, by the size asked for
        var fit = DrawnScan(Card(Scan(600, 300), 1));
        var bigger = DrawnScan(Card(Scan(600, 300), 1.3));
        Assert.Equal(1.3, bigger.W / fit.W, 9);
        Assert.Equal(1.3, bigger.H / fit.H, 9);
        Assert.Equal(fit.X + fit.W / 2, bigger.X + bigger.W / 2, 6);
        // past the largest it stays at the largest
        var one = Scan(600, 300);
        Assert.Equal(DrawnScan(Card(one, tall)), DrawnScan(Card(one, 5)));
    }

    [Fact]
    public void A_signature_signed_on_screen_is_sized_the_same_way()
    {
        var drawn = Session.ExampleSignature();
        var ink = (double size) => Assert.Single(CardDrawing.Front(Measurer, CardGeometry.BuiltIn,
            new CardData("Ana S. Reyes", "HR Associate", 2026, 124, null, null, drawn, size), Ppm).OfType<InkOp>());
        var largest = SignatureInk.Largest(CardConfig.Signature, drawn);
        var at = Math.Min(1.1, largest);
        Assert.Equal(at, ink(at).Scale / ink(1).Scale, 9);
        Assert.Equal(ink(at).Scale, ink(at).WidthScale, 9);
    }

    [Fact]
    public void The_size_is_kept_in_whole_percents_between_half_and_the_largest_and_goes_with_the_card()
    {
        var s = Make.Session();
        s.SetSignatureSize(1.4);
        Assert.Equal(1, s.SignatureSize);                // nothing to size yet

        s.SetSignature(Scan(600, 300));
        Assert.Equal(1, s.SignatureSize);
        s.SetSignatureSize(1.234);
        Assert.Equal(1.23, s.SignatureSize);
        Assert.Equal(1.23, s.CardData().SignatureSize);
        s.SetSignatureSize(0.1);
        Assert.Equal(0.5, s.SignatureSize);
        s.SetSignatureSize(9);
        Assert.Equal(s.SignatureLargest, s.SignatureSize);   // exactly, so the control knows it is there
        // a slider pushed to its end, or a size that shows as the same percent, is the largest too
        s.SetSignatureSize(0.5);
        s.SetSignatureSize(s.SignatureLargest);
        Assert.Equal(s.SignatureLargest, s.SignatureSize);
        s.SetSignatureSize(Math.Round(s.SignatureLargest, 2) - 0.001);
        Assert.Equal(s.SignatureLargest, s.SignatureSize);
        s.SetSignatureSize(s.SignatureLargest - 0.02);
        Assert.Equal(Math.Round(s.SignatureLargest - 0.02, 2), s.SignatureSize, 9);

        // a new signature, signed again or another scan, starts back at the fit
        s.SetSignature(Scan(500, 300, "another.png"));
        Assert.Equal(1, s.SignatureSize);
        s.SetSignatureSize(1.2);
        s.SetSignature(null);
        Assert.Equal(1, s.SignatureSize);
        s.SetSignature(Session.ExampleSignature());
        s.SetSignatureSize(1.1);
        s.ClearCard();
        Assert.Equal(1, s.SignatureSize);
    }

    [Fact]
    public void The_outline_on_the_signature_step_grows_with_a_signature_made_bigger_than_its_box()
    {
        var s = Make.Session();
        var box = CardConfig.Signature.Box;
        Assert.Equal(box, s.SignatureArea());                       // nothing signed: the box

        s.SetSignature(Scan(600, 300));
        AssertNear(box, s.SignatureArea());                         // at the fit, and smaller: the box
        s.SetSignatureSize(0.6);
        AssertNear(box, s.SignatureArea());

        s.SetSignatureSize(9);
        var grown = s.SignatureArea();
        Assert.Equal(box.Y, grown.Y, 9);                            // never up over the title
        Assert.True(grown.Y + grown.H > box.Y + box.H + 2, $"it reaches down to {grown.Y + grown.H:0.00} mm");
        Assert.True(grown.Y + grown.H <= CardConfig.EmployeeNoText.Box.Y);
        Assert.Equal(box.X + box.W / 2, grown.X + grown.W / 2, 9);  // still centred on the box

        static void AssertNear(RectMm want, RectMm got)
        {
            Assert.Equal(want.X, got.X, 9);
            Assert.Equal(want.Y, got.Y, 9);
            Assert.Equal(want.W, got.W, 9);
            Assert.Equal(want.H, got.H, 9);
        }
    }

    [Fact]
    public void The_size_control_shows_once_there_is_a_signature_and_the_wheel_is_its_only_on_the_signature_step()
    {
        var s = Make.Session();
        Make.FillForm(s);
        s.SetSignature(null);
        s.GoStep((int)Step.Sign, force: true);
        Assert.False(Screen.From(s, Windows).Sign.SizeShown);
        Assert.False(Screen.CanSizeSignature(s, front: true, editingMap: false));

        s.SetSignature(Scan(600, 300));
        var v = Screen.From(s, Windows).Sign;
        Assert.True(v.SizeShown);
        Assert.Equal(100, v.SizePercent);
        Assert.Equal(50, v.SizeMinPercent);
        Assert.Equal(s.SignatureLargest * 100, v.SizeMaxPercent);
        Assert.Equal("100 %", v.SizeText.Replace(' ', ' '));
        Assert.False(v.SizeResetEnabled);

        s.SetSignatureSize(1.3);
        v = Screen.From(s, Windows).Sign;
        Assert.Equal(130, v.SizePercent, 9);
        Assert.Equal("130 %", v.SizeText.Replace(' ', ' '));
        Assert.True(v.SizeResetEnabled);

        Assert.True(Screen.CanSizeSignature(s, front: true, editingMap: false));
        Assert.False(Screen.CanSizeSignature(s, front: false, editingMap: false));
        Assert.False(Screen.CanSizeSignature(s, front: true, editingMap: true));
        foreach (var step in new[] { Step.Name, Step.Title, Step.Photo, Step.Check })
        {
            s.GoStep((int)step, force: true);
            Assert.False(Screen.CanSizeSignature(s, front: true, editingMap: false));
        }
        // on those steps the wheel is still the photo's
        s.GoStep((int)Step.Photo, force: true);
        Assert.True(Screen.CanDragPhoto(s, front: true, editingMap: false));
    }
}

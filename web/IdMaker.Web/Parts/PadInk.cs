using IdMaker.Core;

namespace IdMaker.Web.Parts;

/// <summary>
/// The strokes on the signature pad. Kept in pad units, as in the desktop
/// apps: 1000 wide however large the pad is drawn, so a signature made on a
/// phone is the same signature on a large screen.
/// </summary>
public sealed class PadInk
{
    public const double Units = 1000;
    private const double Height = Units / SignatureInk.PadAspect;
    private const double MinInkUnits = 2.5;             // line width at the lightest touch (or the fastest stroke)
    private const double MaxInkUnits = 7.8;
    private const double JitterUnits = 1.5;             // movements smaller than this are the hand, not the signature

    private readonly List<List<InkPoint>> _strokes = new();
    private List<InkPoint>? _current;

    public PadInk(DrawnSignature? existing)
    {
        if (existing is not null) _strokes.AddRange(FitToPad(existing).Strokes.Select(s => s.ToList()));
    }

    public bool HasInk => _strokes.Any(s => s.Count > 0);
    public bool Drawing => _current is not null;
    public DrawnSignature? Value => HasInk ? new DrawnSignature(_strokes.Select(s => (IReadOnlyList<InkPoint>)s.ToList()).ToList()) : null;

    public void Begin(IReadOnlyList<double> trail)
    {
        _strokes.Add(_current = new List<InkPoint>());
        Extend(trail);
    }

    /// <summary>Where the pointer went: three numbers each, across and down as shares of the pad, and pressure.</summary>
    public void Extend(IReadOnlyList<double> trail)
    {
        if (_current is null) return;
        for (var i = 0; i + 2 < trail.Count; i += 3)
        {
            var next = new InkPoint(Math.Clamp(trail[i], 0, 1) * Units, Math.Clamp(trail[i + 1], 0, 1) * Height, trail[i + 2]);
            if (_current.Count > 0)
            {
                var last = _current[^1];
                if (Math.Sqrt((next.X - last.X) * (next.X - last.X) + (next.Y - last.Y) * (next.Y - last.Y)) < JitterUnits)
                {
                    // standing still but pressing harder still thickens the line
                    if (next.Pressure > last.Pressure) _current[^1] = last with { Pressure = next.Pressure };
                    continue;
                }
            }
            _current.Add(next);
        }
    }

    public void End()
    {
        if (_current is { Count: 0 }) _strokes.Remove(_current);
        _current = null;
    }

    public void Clear() { _strokes.Clear(); _current = null; }

    // Strokes from somewhere else are scaled to sit inside the pad; strokes made here already do.
    private static DrawnSignature FitToPad(DrawnSignature sig)
    {
        double maxX = 1, maxY = 1;
        foreach (var s in sig.Strokes) foreach (var p in s) { maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); }
        return maxX <= Units && maxY <= Height ? sig : SignatureInk.Rescale(sig, Math.Min(Units * 0.9 / maxX, Height * 0.9 / maxY));
    }

    /// <summary>The ink as browser.js draws it.</summary>
    public string Drawn() => Value is { } sig
        ? Platform.CanvasRenderer.Segments(SignatureInk.Segments(sig, MinInkUnits, MaxInkUnits)).ToJsonString() : "[]";
}

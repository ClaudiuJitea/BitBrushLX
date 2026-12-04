using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace PluginsBitBrushLX.BoltBaitPack.Support;

/// <summary>One flattened figure of a shape: a polyline, whether it closes, and whether it takes part in the fill.</summary>
internal sealed record ShapeContour(List<(double X, double Y)> Points, bool Closed, bool Filled);

/// <summary>A BoltBait custom shape (Paint.NET <c>SimpleGeometryShape</c> XAML), flattened to polylines.</summary>
internal sealed class ShapeGeometry
{
    private const int CurveSteps = 48;

    public required string Name { get; init; }
    public required List<ShapeContour> Contours { get; init; }
    public required bool EvenOdd { get; init; }
    public double MinX { get; private set; }
    public double MinY { get; private set; }
    public double MaxX { get; private set; }
    public double MaxY { get; private set; }

    private static readonly Lazy<IReadOnlyList<ShapeGeometry>> s_library = new(LoadLibrary);

    /// <summary>The shapes shipped with BoltBait's 612 pack, ordered like the original file names.</summary>
    public static IReadOnlyList<ShapeGeometry> Library => s_library.Value;

    private static IReadOnlyList<ShapeGeometry> LoadLibrary()
    {
        var assembly = typeof(ShapeGeometry).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var shapes = new List<ShapeGeometry>();
        foreach (var resource in resources)
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null) continue;
            var shape = Parse(XDocument.Load(stream));
            if (shape is not null && shape.Contours.Count > 0) shapes.Add(shape);
        }

        // Several originals share a display name ("Cone", "Right Angle", "Right Curve"); number the repeats so
        // every entry in the settings list is distinct.
        var totals = shapes.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.Count());
        var seen = new Dictionary<string, int>();
        var result = new List<ShapeGeometry>();
        foreach (var s in shapes)
        {
            string name = s.Name;
            if (totals[name] > 1)
            {
                seen[name] = seen.GetValueOrDefault(name) + 1;
                name = $"{name} {seen[name]}";
            }
            result.Add(new ShapeGeometry { Name = name, Contours = s.Contours, EvenOdd = s.EvenOdd }.WithBounds());
        }
        return result;
    }

    private ShapeGeometry WithBounds()
    {
        MinX = MinY = double.MaxValue; MaxX = MaxY = double.MinValue;
        foreach (var c in Contours)
            foreach (var (x, y) in c.Points)
            {
                MinX = Math.Min(MinX, x); MaxX = Math.Max(MaxX, x);
                MinY = Math.Min(MinY, y); MaxY = Math.Max(MaxY, y);
            }
        if (MaxX < MinX) { MinX = MinY = 0; MaxX = MaxY = 1; }
        return this;
    }

    // ------------------------------------------------------------------ XAML

    internal static ShapeGeometry? Parse(XDocument doc)
    {
        var root = doc.Root;
        if (root is null) return null;
        string name = ((string?)root.Attribute("DisplayName") ?? "Shape").Trim();
        if (name == "RightCurve") name = "Right Curve";
        var contours = new List<ShapeContour>();
        bool evenOdd = false;

        string? markup = (string?)root.Attribute("Geometry");
        if (markup is not null) evenOdd = ParseMarkup(markup, contours);
        foreach (var child in root.Elements()) evenOdd |= ParseGeometry(child, contours);
        return new ShapeGeometry { Name = name, Contours = contours, EvenOdd = evenOdd };
    }

    /// <summary>Appends the contours of a geometry element and returns whether it asks for the even-odd rule.</summary>
    private static bool ParseGeometry(XElement e, List<ShapeContour> contours)
    {
        bool evenOdd = string.Equals((string?)e.Attribute("FillRule"), "EvenOdd", StringComparison.OrdinalIgnoreCase);
        switch (e.Name.LocalName)
        {
            case "GeometryGroup":
                foreach (var child in e.Elements()) ParseGeometry(child, contours);
                return evenOdd;
            case "PathGeometry":
                string? figures = (string?)e.Attribute("Figures");
                if (figures is not null) evenOdd |= ParseMarkup(figures, contours);
                foreach (var figure in e.Elements().Where(x => x.Name.LocalName == "PathFigure")) ParseFigure(figure, contours);
                return evenOdd;
            case "EllipseGeometry":
            {
                var (cx, cy) = ParsePoint((string?)e.Attribute("Center") ?? "0,0");
                double rx = Num((string?)e.Attribute("RadiusX")), ry = Num((string?)e.Attribute("RadiusY"));
                var pts = new List<(double, double)>();
                int n = CurveSteps * 2;
                for (int i = 0; i < n; i++)
                {
                    double t = 2 * Math.PI * i / n;
                    pts.Add((cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)));
                }
                contours.Add(new ShapeContour(pts, true, true));
                return false;
            }
            case "LineGeometry":
            {
                var a = ParsePoint((string?)e.Attribute("StartPoint") ?? "0,0");
                var b = ParsePoint((string?)e.Attribute("EndPoint") ?? "0,0");
                contours.Add(new ShapeContour(new List<(double, double)> { a, b }, false, false));
                return false;
            }
            case "RectangleGeometry":
            {
                var v = Numbers((string?)e.Attribute("Rect") ?? "0,0,0,0");
                if (v.Count < 4) return false;
                double rx = Math.Min(Num((string?)e.Attribute("RadiusX")), v[2] / 2);
                double ry = Math.Min(Num((string?)e.Attribute("RadiusY")), v[3] / 2);
                contours.Add(new ShapeContour(RoundedRect(v[0], v[1], v[2], v[3], rx, ry), true, true));
                return false;
            }
            default:
                return false;
        }
    }

    private static void ParseFigure(XElement figure, List<ShapeContour> contours)
    {
        var start = ParsePoint((string?)figure.Attribute("StartPoint") ?? "0,0");
        bool closed = string.Equals((string?)figure.Attribute("IsClosed"), "True", StringComparison.OrdinalIgnoreCase);
        bool filled = !string.Equals((string?)figure.Attribute("IsFilled"), "False", StringComparison.OrdinalIgnoreCase);
        var pts = new List<(double X, double Y)> { start };
        foreach (var seg in figure.Elements())
        {
            var cur = pts[^1];
            switch (seg.Name.LocalName)
            {
                case "LineSegment":
                    pts.Add(ParsePoint((string?)seg.Attribute("Point") ?? "0,0"));
                    break;
                case "PolyLineSegment":
                    pts.AddRange(Pairs((string?)seg.Attribute("Points") ?? ""));
                    break;
                case "BezierSegment":
                    Cubic(pts, cur, ParsePoint((string?)seg.Attribute("Point1") ?? "0,0"),
                        ParsePoint((string?)seg.Attribute("Point2") ?? "0,0"), ParsePoint((string?)seg.Attribute("Point3") ?? "0,0"));
                    break;
                case "PolyBezierSegment":
                {
                    var p = Pairs((string?)seg.Attribute("Points") ?? "");
                    for (int i = 0; i + 2 < p.Count; i += 3) Cubic(pts, pts[^1], p[i], p[i + 1], p[i + 2]);
                    break;
                }
                case "QuadraticBezierSegment":
                    Quad(pts, cur, ParsePoint((string?)seg.Attribute("Point1") ?? "0,0"), ParsePoint((string?)seg.Attribute("Point2") ?? "0,0"));
                    break;
                case "ArcSegment":
                {
                    var size = ParsePoint((string?)seg.Attribute("Size") ?? "0,0");
                    bool large = string.Equals((string?)seg.Attribute("IsLargeArc"), "True", StringComparison.OrdinalIgnoreCase);
                    bool clockwise = string.Equals((string?)seg.Attribute("SweepDirection"), "Clockwise", StringComparison.OrdinalIgnoreCase);
                    Arc(pts, cur, ParsePoint((string?)seg.Attribute("Point") ?? "0,0"), size.X, size.Y,
                        Num((string?)seg.Attribute("RotationAngle")), large, clockwise);
                    break;
                }
            }
        }
        contours.Add(new ShapeContour(pts, closed, filled));
    }

    // ------------------------------------------------------------------ path mini-language

    /// <summary>Parses WPF path markup ("F1 M 0,0 L 10,0 C ... Z") and returns whether it selects the even-odd rule.</summary>
    internal static bool ParseMarkup(string markup, List<ShapeContour> contours)
    {
        var tokens = Tokenize(markup);
        int i = 0;
        bool evenOdd = true; // WPF path markup defaults to EvenOdd (F0)
        char cmd = 'M';
        List<(double X, double Y)>? pts = null;
        bool closed = false;
        (double X, double Y) cur = (0, 0), start = (0, 0), lastCtrl = (0, 0);
        char lastCmd = ' ';

        void Flush()
        {
            if (pts is { Count: > 1 }) contours.Add(new ShapeContour(pts, closed, true));
            pts = null; closed = false;
        }
        bool HasNumber() => i < tokens.Count && tokens[i].Number.HasValue;
        double Next() => tokens[i++].Number!.Value;

        while (i < tokens.Count)
        {
            if (tokens[i].Command is char c)
            {
                i++;
                if (c is 'F' or 'f')
                {
                    if (HasNumber()) evenOdd = Next() == 0;
                    continue;
                }
                cmd = c;
                if (cmd is 'Z' or 'z')
                {
                    if (pts is not null) { closed = true; cur = start; Flush(); }
                    lastCmd = cmd;
                    continue;
                }
            }
            else if (!HasNumber()) { i++; continue; }

            if (!HasNumber()) continue;
            bool rel = char.IsLower(cmd);
            (double X, double Y) P(double x, double y) => rel ? (cur.X + x, cur.Y + y) : (x, y);
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    Flush();
                    cur = start = P(Next(), Next());
                    pts = new List<(double X, double Y)> { cur };
                    cmd = rel ? 'l' : 'L'; // extra pairs after a move are lines
                    break;
                case 'L':
                    pts ??= new List<(double X, double Y)> { cur };
                    cur = P(Next(), Next()); pts.Add(cur);
                    break;
                case 'H':
                    pts ??= new List<(double X, double Y)> { cur };
                    { double x = Next(); cur = (rel ? cur.X + x : x, cur.Y); pts.Add(cur); }
                    break;
                case 'V':
                    pts ??= new List<(double X, double Y)> { cur };
                    { double y = Next(); cur = (cur.X, rel ? cur.Y + y : y); pts.Add(cur); }
                    break;
                case 'C':
                {
                    pts ??= new List<(double X, double Y)> { cur };
                    var c1 = P(Next(), Next()); var c2 = P(Next(), Next()); var end = P(Next(), Next());
                    Cubic(pts, cur, c1, c2, end); lastCtrl = c2; cur = end;
                    break;
                }
                case 'S':
                {
                    pts ??= new List<(double X, double Y)> { cur };
                    var c1 = lastCmd is 'C' or 'c' or 'S' or 's' ? (2 * cur.X - lastCtrl.X, 2 * cur.Y - lastCtrl.Y) : cur;
                    var c2 = P(Next(), Next()); var end = P(Next(), Next());
                    Cubic(pts, cur, c1, c2, end); lastCtrl = c2; cur = end;
                    break;
                }
                case 'Q':
                {
                    pts ??= new List<(double X, double Y)> { cur };
                    var c1 = P(Next(), Next()); var end = P(Next(), Next());
                    Quad(pts, cur, c1, end); lastCtrl = c1; cur = end;
                    break;
                }
                case 'T':
                {
                    pts ??= new List<(double X, double Y)> { cur };
                    var c1 = lastCmd is 'Q' or 'q' or 'T' or 't' ? (2 * cur.X - lastCtrl.X, 2 * cur.Y - lastCtrl.Y) : cur;
                    var end = P(Next(), Next());
                    Quad(pts, cur, c1, end); lastCtrl = c1; cur = end;
                    break;
                }
                case 'A':
                {
                    pts ??= new List<(double X, double Y)> { cur };
                    double rx = Next(), ry = Next(), rot = Next();
                    bool large = Next() != 0, sweep = Next() != 0;
                    var end = P(Next(), Next());
                    Arc(pts, cur, end, rx, ry, rot, large, sweep); cur = end;
                    break;
                }
                default:
                    i++;
                    break;
            }
            lastCmd = cmd;
        }
        Flush();
        return evenOdd;
    }

    private readonly record struct Token(char? Command, double? Number);

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (char.IsLetter(c) && c is not ('e' or 'E'))
            {
                tokens.Add(new Token(c, null)); i++;
                continue;
            }
            int j = i;
            if (s[j] is '+' or '-') j++;
            while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.')) j++;
            if (j < s.Length && s[j] is 'e' or 'E')
            {
                j++;
                if (j < s.Length && s[j] is '+' or '-') j++;
                while (j < s.Length && char.IsDigit(s[j])) j++;
            }
            if (j == i) { i++; continue; }
            if (double.TryParse(s.AsSpan(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                tokens.Add(new Token(null, v));
            i = j;
        }
        return tokens;
    }

    // ------------------------------------------------------------------ curve flattening

    private static void Cubic(List<(double X, double Y)> pts, (double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3)
    {
        for (int s = 1; s <= CurveSteps; s++)
        {
            double t = (double)s / CurveSteps, u = 1 - t;
            double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            pts.Add((a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y));
        }
    }

    private static void Quad(List<(double X, double Y)> pts, (double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2)
    {
        for (int s = 1; s <= CurveSteps; s++)
        {
            double t = (double)s / CurveSteps, u = 1 - t;
            pts.Add((u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X, u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y));
        }
    }

    /// <summary>Elliptical arc from <paramref name="p0"/> to <paramref name="p1"/> (SVG/WPF endpoint parameterisation, y down).</summary>
    private static void Arc(List<(double X, double Y)> pts, (double X, double Y) p0, (double X, double Y) p1,
        double rx, double ry, double rotationDeg, bool largeArc, bool clockwise)
    {
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        if (rx < 1e-9 || ry < 1e-9 || (Math.Abs(p0.X - p1.X) < 1e-9 && Math.Abs(p0.Y - p1.Y) < 1e-9))
        {
            pts.Add(p1);
            return;
        }
        double phi = rotationDeg * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (p0.X - p1.X) / 2, dy = (p0.Y - p1.Y) / 2;
        double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
        double lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if (lambda > 1) { double k = Math.Sqrt(lambda); rx *= k; ry *= k; }
        double num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
        double den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        double coef = Math.Sqrt(Math.Max(0, num / den)) * (largeArc == clockwise ? -1 : 1);
        double cxp = coef * rx * y1 / ry, cyp = -coef * ry * x1 / rx;
        double cx = cos * cxp - sin * cyp + (p0.X + p1.X) / 2;
        double cy = sin * cxp + cos * cyp + (p0.Y + p1.Y) / 2;
        double theta1 = Math.Atan2((y1 - cyp) / ry, (x1 - cxp) / rx);
        double theta2 = Math.Atan2((-y1 - cyp) / ry, (-x1 - cxp) / rx);
        double delta = theta2 - theta1;
        if (clockwise && delta < 0) delta += 2 * Math.PI;
        else if (!clockwise && delta > 0) delta -= 2 * Math.PI;
        int steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(delta) / (2 * Math.PI) * CurveSteps * 2));
        for (int s = 1; s < steps; s++)
        {
            double t = theta1 + delta * s / steps;
            double ex = rx * Math.Cos(t), ey = ry * Math.Sin(t);
            pts.Add((cos * ex - sin * ey + cx, sin * ex + cos * ey + cy));
        }
        pts.Add(p1);
    }

    private static List<(double X, double Y)> RoundedRect(double x, double y, double w, double h, double rx, double ry)
    {
        if (rx <= 0 || ry <= 0)
            return new() { (x, y), (x + w, y), (x + w, y + h), (x, y + h) };
        var pts = new List<(double X, double Y)>();
        void Corner(double cx, double cy, double a0)
        {
            const int n = 12;
            for (int i = 0; i <= n; i++)
            {
                double t = a0 + Math.PI / 2 * i / n;
                pts.Add((cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)));
            }
        }
        Corner(x + w - rx, y + ry, -Math.PI / 2);
        Corner(x + w - rx, y + h - ry, 0);
        Corner(x + rx, y + h - ry, Math.PI / 2);
        Corner(x + rx, y + ry, Math.PI);
        return pts;
    }

    // ------------------------------------------------------------------ attribute values

    private static double Num(string? s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    private static List<double> Numbers(string s)
        => Tokenize(s).Where(t => t.Number.HasValue).Select(t => t.Number!.Value).ToList();

    private static (double X, double Y) ParsePoint(string s)
    {
        var v = Numbers(s);
        return v.Count >= 2 ? (v[0], v[1]) : (0, 0);
    }

    private static List<(double X, double Y)> Pairs(string s)
    {
        var v = Numbers(s);
        var result = new List<(double X, double Y)>();
        for (int i = 0; i + 1 < v.Count; i += 2) result.Add((v[i], v[i + 1]));
        return result;
    }
}

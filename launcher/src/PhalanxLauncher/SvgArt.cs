// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.
//
// A small renderer for the subset of SVG the Phalanx logo files use, so that the window, the
// .ico and the files in assets\ all come from the same drawing and nothing but .NET is needed
// to make them. Supported: <svg viewBox>, <g>, <path>, <circle>, <rect> with solid fill and
// stroke (width, linecap, linejoin), fill-rule and opacity. No transforms, gradients or CSS.

using System.Drawing.Drawing2D;
using System.Globalization;
using System.Xml.Linq;

namespace PhalanxLauncher;

public sealed class SvgArt
{
    private sealed record Shape(GraphicsPath Path, Color? Fill, Color? Stroke, float StrokeWidth, LineCap Cap, LineJoin Join);

    private readonly List<Shape> _shapes = new();

    public RectangleF ViewBox { get; private set; }

    public static SvgArt Parse(string svgText)
    {
        var art = new SvgArt();
        var root = XDocument.Parse(svgText).Root ?? throw new FormatException("empty SVG");
        var vb = Numbers((string?)root.Attribute("viewBox") ?? throw new FormatException("the SVG has no viewBox"));
        if (vb.Count != 4) throw new FormatException("viewBox needs four numbers");
        art.ViewBox = new RectangleF(vb[0], vb[1], vb[2], vb[3]);
        art.Walk(root, new Style());
        return art;
    }

    private sealed record Style
    {
        public string Fill = "#000000";
        public string Stroke = "none";
        public float StrokeWidth = 1;
        public string Cap = "butt";
        public string Join = "miter";
        public string FillRule = "nonzero";
        public float Opacity = 1;
    }

    private void Walk(XElement parent, Style inherited)
    {
        foreach (var e in parent.Elements())
        {
            var s = inherited with { };
            if ((string?)e.Attribute("fill") is { } f) s.Fill = f;
            if ((string?)e.Attribute("stroke") is { } st) s.Stroke = st;
            if ((string?)e.Attribute("stroke-width") is { } sw) s.StrokeWidth = F(sw);
            if ((string?)e.Attribute("stroke-linecap") is { } c) s.Cap = c;
            if ((string?)e.Attribute("stroke-linejoin") is { } j) s.Join = j;
            if ((string?)e.Attribute("fill-rule") is { } fr) s.FillRule = fr;
            if ((string?)e.Attribute("opacity") is { } o) s.Opacity = inherited.Opacity * F(o);

            switch (e.Name.LocalName)
            {
                case "g":
                    Walk(e, s);
                    break;
                case "path":
                    Add(PathData((string?)e.Attribute("d") ?? ""), s);
                    break;
                case "circle":
                {
                    float cx = F((string?)e.Attribute("cx") ?? "0"), cy = F((string?)e.Attribute("cy") ?? "0"), r = F((string?)e.Attribute("r") ?? "0");
                    var p = new GraphicsPath();
                    p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
                    Add(p, s);
                    break;
                }
                case "rect":
                {
                    float x = F((string?)e.Attribute("x") ?? "0"), y = F((string?)e.Attribute("y") ?? "0");
                    float w = F((string?)e.Attribute("width") ?? "0"), h = F((string?)e.Attribute("height") ?? "0");
                    float rx = F((string?)e.Attribute("rx") ?? "0");
                    Add(rx > 0
                        ? PathData(string.Create(CultureInfo.InvariantCulture,
                            $"M{x + rx},{y} H{x + w - rx} A{rx},{rx} 0 0 1 {x + w},{y + rx} V{y + h - rx} A{rx},{rx} 0 0 1 {x + w - rx},{y + h} H{x + rx} A{rx},{rx} 0 0 1 {x},{y + h - rx} V{y + rx} A{rx},{rx} 0 0 1 {x + rx},{y} Z"))
                        : PathData(string.Create(CultureInfo.InvariantCulture, $"M{x},{y} H{x + w} V{y + h} H{x} Z")), s);
                    break;
                }
            }
        }
    }

    private void Add(GraphicsPath path, Style s)
    {
        path.FillMode = s.FillRule == "evenodd" ? FillMode.Alternate : FillMode.Winding;
        _shapes.Add(new Shape(path, Paint(s.Fill, s.Opacity), Paint(s.Stroke, s.Opacity), s.StrokeWidth,
            s.Cap switch { "round" => LineCap.Round, "square" => LineCap.Square, _ => LineCap.Flat },
            s.Join switch { "round" => LineJoin.Round, "bevel" => LineJoin.Bevel, _ => LineJoin.Miter }));
    }

    private static Color? Paint(string value, float opacity)
    {
        value = value.Trim();
        if (value.Length == 0 || value == "none") return null;
        if (value[0] != '#') throw new FormatException($"only #rgb and #rrggbb colours are read, not '{value}'");
        string hex = value[1..];
        if (hex.Length == 3) hex = string.Concat(hex.Select(ch => new string(ch, 2)));
        int rgb = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb((int)MathF.Round(255 * Math.Clamp(opacity, 0, 1)), (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    }

    private static float F(string s) => float.Parse(s.Trim(), CultureInfo.InvariantCulture);

    private static List<float> Numbers(string s)
    {
        var list = new List<float>();
        int i = 0;
        while (TryNumber(s, ref i, out float v)) list.Add(v);
        return list;
    }

    private static void SkipSeparators(string s, ref int i)
    {
        while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
    }

    private static bool TryNumber(string s, ref int i, out float value)
    {
        SkipSeparators(s, ref i);
        int start = i;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
        bool digits = false, dot = false;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || (s[i] == '.' && !dot)))
        {
            if (s[i] == '.') dot = true; else digits = true;
            i++;
        }
        if (digits && i < s.Length && (s[i] == 'e' || s[i] == 'E'))
        {
            int save = i++;
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
            if (i < s.Length && char.IsAsciiDigit(s[i])) while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            else i = save;
        }
        if (!digits)
        {
            i = start;
            value = 0;
            return false;
        }
        value = float.Parse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        return true;
    }

    // An arc flag is a single 0 or 1 and may be written without a separator after it.
    private static bool TryFlag(string s, ref int i, out bool flag)
    {
        SkipSeparators(s, ref i);
        flag = false;
        if (i >= s.Length || (s[i] != '0' && s[i] != '1')) return false;
        flag = s[i++] == '1';
        return true;
    }

    /// <summary>SVG path data to a GDI+ path (all of M L H V C S Q T A Z, absolute and relative).</summary>
    public static GraphicsPath PathData(string d)
    {
        var path = new GraphicsPath();
        PointF cur = default, start = default, lastCtl = default;
        char cmd = ' ', prev = ' ';
        int i = 0;
        bool open = false;

        float Num()
        {
            if (!TryNumber(d, ref i, out float v)) throw new FormatException($"a number is missing in the path at {i}: {d}");
            return v;
        }

        void Begin()
        {
            if (!open)
            {
                path.StartFigure();
                open = true;
            }
        }

        while (true)
        {
            SkipSeparators(d, ref i);
            if (i >= d.Length) break;
            if (char.IsAsciiLetter(d[i])) cmd = d[i++];
            else if (cmd == ' ') throw new FormatException("path data must begin with a command");
            else if (cmd == 'M') cmd = 'L';
            else if (cmd == 'm') cmd = 'l';

            bool rel = char.IsLower(cmd);
            PointF P(float x, float y) => rel ? new PointF(cur.X + x, cur.Y + y) : new PointF(x, y);

            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    cur = P(Num(), Num());
                    start = cur;
                    open = false;
                    break;
                case 'L':
                {
                    var p = P(Num(), Num());
                    Begin();
                    path.AddLine(cur, p);
                    cur = p;
                    break;
                }
                case 'H':
                {
                    float x = Num();
                    var p = new PointF(rel ? cur.X + x : x, cur.Y);
                    Begin();
                    path.AddLine(cur, p);
                    cur = p;
                    break;
                }
                case 'V':
                {
                    float y = Num();
                    var p = new PointF(cur.X, rel ? cur.Y + y : y);
                    Begin();
                    path.AddLine(cur, p);
                    cur = p;
                    break;
                }
                case 'C':
                {
                    var c1 = P(Num(), Num());
                    var c2 = P(Num(), Num());
                    var p = P(Num(), Num());
                    Begin();
                    path.AddBezier(cur, c1, c2, p);
                    lastCtl = c2;
                    cur = p;
                    break;
                }
                case 'S':
                {
                    var c1 = char.ToUpperInvariant(prev) is 'C' or 'S' ? new PointF(2 * cur.X - lastCtl.X, 2 * cur.Y - lastCtl.Y) : cur;
                    var c2 = P(Num(), Num());
                    var p = P(Num(), Num());
                    Begin();
                    path.AddBezier(cur, c1, c2, p);
                    lastCtl = c2;
                    cur = p;
                    break;
                }
                case 'Q':
                {
                    var q = P(Num(), Num());
                    var p = P(Num(), Num());
                    Begin();
                    Quadratic(path, cur, q, p);
                    lastCtl = q;
                    cur = p;
                    break;
                }
                case 'T':
                {
                    var q = char.ToUpperInvariant(prev) is 'Q' or 'T' ? new PointF(2 * cur.X - lastCtl.X, 2 * cur.Y - lastCtl.Y) : cur;
                    var p = P(Num(), Num());
                    Begin();
                    Quadratic(path, cur, q, p);
                    lastCtl = q;
                    cur = p;
                    break;
                }
                case 'A':
                {
                    float rx = Num(), ry = Num(), rot = Num();
                    if (!TryFlag(d, ref i, out bool large) || !TryFlag(d, ref i, out bool sweep)) throw new FormatException("an arc flag is missing");
                    var p = P(Num(), Num());
                    Begin();
                    Arc(path, cur, rx, ry, rot, large, sweep, p);
                    cur = p;
                    break;
                }
                case 'Z':
                    if (open) path.CloseFigure();
                    open = false;
                    cur = start;
                    break;
                default:
                    throw new FormatException($"path command '{cmd}' is not read");
            }
            prev = cmd;
        }
        return path;
    }

    private static void Quadratic(GraphicsPath path, PointF p0, PointF q, PointF p1)
    {
        var c1 = new PointF(p0.X + 2f / 3f * (q.X - p0.X), p0.Y + 2f / 3f * (q.Y - p0.Y));
        var c2 = new PointF(p1.X + 2f / 3f * (q.X - p1.X), p1.Y + 2f / 3f * (q.Y - p1.Y));
        path.AddBezier(p0, c1, c2, p1);
    }

    // The endpoint form of an elliptical arc to its centre form (SVG 1.1, appendix F.6.5), then
    // one cubic curve for each quarter turn at most.
    private static void Arc(GraphicsPath path, PointF p0, float rxIn, float ryIn, float rotationDeg, bool large, bool sweep, PointF p1)
    {
        double rx = Math.Abs(rxIn), ry = Math.Abs(ryIn);
        if (rx == 0 || ry == 0 || p0 == p1)
        {
            path.AddLine(p0, p1);
            return;
        }
        double phi = rotationDeg * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (p0.X - p1.X) / 2.0, dy = (p0.Y - p1.Y) / 2.0;
        double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
        double lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if (lambda > 1)
        {
            double root = Math.Sqrt(lambda);
            rx *= root;
            ry *= root;
        }
        double num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
        double den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        double k = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, num / den));
        double cxp = k * rx * y1 / ry, cyp = -k * ry * x1 / rx;
        double cx = cos * cxp - sin * cyp + (p0.X + p1.X) / 2.0, cy = sin * cxp + cos * cyp + (p0.Y + p1.Y) / 2.0;
        double a0 = Math.Atan2((y1 - cyp) / ry, (x1 - cxp) / rx);
        double a1 = Math.Atan2((-y1 - cyp) / ry, (-x1 - cxp) / rx);
        double delta = a1 - a0;
        if (sweep && delta < 0) delta += 2 * Math.PI;
        if (!sweep && delta > 0) delta -= 2 * Math.PI;

        int parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9));
        double step = delta / parts, t = 4.0 / 3.0 * Math.Tan(step / 4);
        PointF At(double a) => new((float)(cx + rx * Math.Cos(a) * cos - ry * Math.Sin(a) * sin), (float)(cy + rx * Math.Cos(a) * sin + ry * Math.Sin(a) * cos));
        PointF Tangent(double a) => new((float)(-rx * Math.Sin(a) * cos - ry * Math.Cos(a) * sin), (float)(-rx * Math.Sin(a) * sin + ry * Math.Cos(a) * cos));
        var from = p0;
        for (int n = 0; n < parts; n++)
        {
            double b0 = a0 + n * step, b1 = b0 + step;
            var to = n == parts - 1 ? p1 : At(b1);
            var d0 = Tangent(b0);
            var d1 = Tangent(b1);
            path.AddBezier(from,
                new PointF(from.X + (float)t * d0.X, from.Y + (float)t * d0.Y),
                new PointF(to.X - (float)t * d1.X, to.Y - (float)t * d1.Y),
                to);
            from = to;
        }
    }

    /// <summary>Draws the picture into <paramref name="target"/>, keeping its shape, centred.</summary>
    public void Draw(Graphics g, RectangleF target)
    {
        float scale = Math.Min(target.Width / ViewBox.Width, target.Height / ViewBox.Height);
        float ox = target.X + (target.Width - ViewBox.Width * scale) / 2 - ViewBox.X * scale;
        float oy = target.Y + (target.Height - ViewBox.Height * scale) / 2 - ViewBox.Y * scale;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(ox, oy);
        g.ScaleTransform(scale, scale);
        foreach (var s in _shapes)
        {
            if (s.Fill is { } fill)
            {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, s.Path);
            }
            if (s.Stroke is { } stroke && s.StrokeWidth > 0)
            {
                using var pen = new Pen(stroke, s.StrokeWidth) { StartCap = s.Cap, EndCap = s.Cap, LineJoin = s.Join, MiterLimit = 4 };
                g.DrawPath(pen, s.Path);
            }
        }
        g.Restore(state);
    }

    /// <summary>A bitmap of the picture, drawn larger and reduced so that small sizes stay clean.</summary>
    public Bitmap Render(int width, int height, int oversample = 4)
    {
        oversample = Math.Clamp(oversample, 1, Math.Max(1, 2048 / Math.Max(width, height)));
        using var big = new Bitmap(width * oversample, height * oversample, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.Clear(Color.Transparent);
            Draw(g, new RectangleF(0, 0, big.Width, big.Height));
        }
        if (oversample == 1) return new Bitmap(big);
        var small = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using var attrs = new System.Drawing.Imaging.ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(big, new Rectangle(0, 0, width, height), 0, 0, big.Width, big.Height, GraphicsUnit.Pixel, attrs);
        }
        return small;
    }
}

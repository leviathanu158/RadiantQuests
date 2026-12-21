// Radiant Quests data file maker: top-down plans of hall setups and base-game walled places (for the hall redesign). GPLv3 or later.
using System.Numerics;
using System.Text;

static class PlanDraw
{
    /// <summary>A shape to draw: its footprint (its mesh's corner points, own frame), where it stands and how it is turned.</summary>
    public record Shape(string Name, Vector2 At, Quaternion Turn, List<Vector2> Foot, string Kind, string Target = "");

    static Vector2 Turned(Vector2 p, Quaternion q) { var v = Vector3.Transform(new Vector3(p.X, 0, p.Y), q); return new(v.X, v.Z); }

    /// <summary>One plan as an SVG (north up, 1 unit = scale px), labelled houses, walls grey, a 100-unit scale bar.</summary>
    public static string Svg(string title, List<Shape> shapes, float half = 650, float scale = 0.45f)
    {
        var sb = new StringBuilder();
        float size = half * 2 * scale;
        sb.Append($"<figure><svg width=\"{size:0}\" height=\"{size + 20:0}\" viewBox=\"{-half} {-half} {half * 2} {half * 2 + 40}\">");
        sb.Append($"<rect x=\"{-half}\" y=\"{-half}\" width=\"{half * 2}\" height=\"{half * 2}\" fill=\"#d8c9a8\"/>");
        var labels = new StringBuilder();
        foreach (var s in shapes.OrderBy(s => s.Kind == "house" ? 2 : s.Kind == "wall" ? 1 : 0))
        {
            float x0 = s.Foot.Min(p => p.X), x1 = s.Foot.Max(p => p.X), z0 = s.Foot.Min(p => p.Y), z1 = s.Foot.Max(p => p.Y);
            if (x1 - x0 < 14) { float m = (x0 + x1) / 2; x0 = m - 7; x1 = m + 7; }   // (walls are drawn 14 thick)
            var pts = new[] { new Vector2(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1) }.Select(p => Turned(p, s.Turn) + s.At);
            string fill = s.Kind switch { "wall" => "#6b6b6b", "gate" => "#3a2a1a", "house" => "#b5651d", "cage" => "#7a3b8c", "tower" => "#4a6b8a", _ => "#9aa" };
            sb.Append($"<polygon points=\"{string.Join(" ", pts.Select(p => $"{p.X:0},{-p.Y:0}"))}\" fill=\"{fill}\" stroke=\"#222\" stroke-width=\"2\" opacity=\"0.9\"/>");
            if (s.Kind is "house" or "cage")
            {
                // (Where the house's front is: its own +Z side, a short line.)
                var front = Turned(new Vector2((x0 + x1) / 2, z1 + 25), s.Turn) + s.At;
                var mid = Turned(new Vector2((x0 + x1) / 2, (z0 + z1) / 2), s.Turn) + s.At;
                sb.Append($"<line x1=\"{mid.X:0}\" y1=\"{-mid.Y:0}\" x2=\"{front.X:0}\" y2=\"{-front.Y:0}\" stroke=\"#fff\" stroke-width=\"6\"/>");
                labels.Append($"<text x=\"{mid.X:0}\" y=\"{-mid.Y:0}\" font-size=\"30\" text-anchor=\"middle\" fill=\"#000\" stroke=\"#fff\" stroke-width=\"6\" paint-order=\"stroke\">{System.Net.WebUtility.HtmlEncode(s.Name)}</text>");
            }
        }
        sb.Append(labels);
        sb.Append($"<line x1=\"{-half + 20}\" y1=\"{half + 25}\" x2=\"{-half + 120}\" y2=\"{half + 25}\" stroke=\"#000\" stroke-width=\"6\"/><text x=\"{-half + 130}\" y=\"{half + 35}\" font-size=\"28\">100 units</text>");
        sb.Append($"</svg><figcaption>{System.Net.WebUtility.HtmlEncode(title)}</figcaption></figure>");
        return sb.ToString();
    }

    public static void Page(string path, string heading, IEnumerable<string> figures, string intro = "")
    {
        var sb = new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + heading + "</title><style>body{font-family:sans-serif;background:#f4efe4;margin:20px}"
            + "figure{display:inline-block;margin:10px;vertical-align:top;background:#fff;padding:8px;border-radius:6px}figcaption{max-width:600px;font-size:14px;margin-top:4px}</style></head><body>");
        sb.Append($"<h1>{heading}</h1>{intro}");
        foreach (var f in figures) sb.Append(f);
        sb.Append("</body></html>");
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine($"wrote {path}");
    }

    /// <summary>The world from above (north up): towns as small grey dots with names, halls as big numbered dots with a list beside.</summary>
    public static void WorldMap(string path, List<(Vector2 At, string Name)> towns, List<(Vector2 At, string Label, bool Outpost)> halls)
    {
        const float half = 140000, scale = 1000f / (2 * half);
        float X(float x) => (x + half) * scale;
        float Y(float z) => (half - z) * scale;
        var sb = new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Guild halls</title></head><body style=\"font-family:sans-serif;background:#f4efe4\">");
        sb.Append("<h2>Guild halls on the map</h2><div style=\"display:flex;gap:20px\"><svg width=\"1000\" height=\"1000\" style=\"background:#d8c9a8\">");
        foreach (var (at, name) in towns)
        {
            sb.Append($"<circle cx=\"{X(at.X):0}\" cy=\"{Y(at.Y):0}\" r=\"3\" fill=\"#555\"/>");
            if (name.Length > 0) sb.Append($"<text x=\"{X(at.X) + 4:0}\" y=\"{Y(at.Y) + 3:0}\" font-size=\"8\" fill=\"#444\">{System.Net.WebUtility.HtmlEncode(name)}</text>");
        }
        for (int i = 0; i < halls.Count; i++)
        {
            var (at, _, outpost) = halls[i];
            sb.Append($"<circle cx=\"{X(at.X):0}\" cy=\"{Y(at.Y):0}\" r=\"11\" fill=\"{(outpost ? "#4a6b8a" : "#b5651d")}\" stroke=\"#000\" stroke-width=\"2\"/>");
            sb.Append($"<text x=\"{X(at.X):0}\" y=\"{Y(at.Y) + 4:0}\" font-size=\"11\" font-weight=\"bold\" text-anchor=\"middle\" fill=\"#fff\">{i + 1}</text>");
        }
        sb.Append("</svg><ol style=\"font-size:14px\">");
        foreach (var (_, label, _) in halls) sb.Append($"<li>{System.Net.WebUtility.HtmlEncode(label)}</li>");
        sb.Append("</ol></div></body></html>");
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine($"wrote {path}");
    }
}

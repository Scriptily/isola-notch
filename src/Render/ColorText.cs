using System.Globalization;
using System.Text.RegularExpressions;
using Vortice.Mathematics;

namespace Isola.Render;

/// <summary>
/// A color as text and back, and as hue, saturation and brightness for a color wheel. Text is read the way people
/// write colors ("#8b5cf6", "8B5CF6", "#abc", "rgb(139, 92, 246)", "139 92 246") and always written back as "#8B5CF6".
/// </summary>
public static partial class ColorText
{
    [GeneratedRegex(@"^\s*#?\s*([0-9a-fA-F]{6}|[0-9a-fA-F]{3})\s*$")] private static partial Regex HexRx();
    [GeneratedRegex(@"^\s*(?:rgba?\s*\(\s*)?(\d{1,3})\s*[,\s]\s*(\d{1,3})\s*[,\s]\s*(\d{1,3})\s*(?:[,\s]\s*[\d.]+\s*)?\)?\s*$", RegexOptions.IgnoreCase)] private static partial Regex RgbRx();

    public static bool TryParse(string s, out Color4 c)
    {
        c = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var m = HexRx().Match(s);
        if (m.Success)
        {
            string h = m.Groups[1].Value;
            if (h.Length == 3) h = string.Concat(h.Select(ch => new string(ch, 2)));
            int v = int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            c = new Color4(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1);
            return true;
        }
        m = RgbRx().Match(s);
        if (!m.Success) return false;
        int r = int.Parse(m.Groups[1].Value), g = int.Parse(m.Groups[2].Value), b = int.Parse(m.Groups[3].Value);
        if (r > 255 || g > 255 || b > 255) return false;
        c = new Color4(r / 255f, g / 255f, b / 255f, 1);
        return true;
    }

    public static string Hex(Color4 c) =>
        $"#{(int)Math.Round(Math.Clamp(c.R, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.G, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.B, 0, 1) * 255):X2}";

    /// <summary>Hue 0..1 (red at 0, round through yellow, green, blue), saturation and brightness 0..1.</summary>
    public static Color4 FromHsv(float h, float s, float v)
    {
        h = (h % 1 + 1) % 1 * 6;
        int i = (int)Math.Floor(h);
        float f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        return (i % 6) switch
        {
            0 => new Color4(v, t, p, 1), 1 => new Color4(q, v, p, 1), 2 => new Color4(p, v, t, 1),
            3 => new Color4(p, q, v, 1), 4 => new Color4(t, p, v, 1), _ => new Color4(v, p, q, 1),
        };
    }

    public static (float h, float s, float v) ToHsv(Color4 c)
    {
        float max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), d = max - min;
        float h = 0;
        if (d > 1e-6f)
        {
            if (max == c.R) h = ((c.G - c.B) / d % 6 + 6) % 6;
            else if (max == c.G) h = (c.B - c.R) / d + 2;
            else h = (c.R - c.G) / d + 4;
            h /= 6;
        }
        return (h, max <= 0 ? 0 : d / max, max);
    }
}

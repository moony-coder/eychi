using System.Globalization;
using System.Security;
using System.Text;
namespace Eychi.Services;

/// <summary>The board as an SVG picture: to save a lesson for the students, and to check drawings without a screen.</summary>
public static class BoardSvg
{
    public static string Colour(string name) => name switch
    {
        "red" => "#D64541", "blue" => "#1F6FD1", "green" => "#1E8E5A", "orange" => "#D9791E", "purple" => "#7B4FC9", _ => "#14181F"
    };

    public static string Render(BoardState s)
    {
        string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        string E(string t) => SecurityElement.Escape(t) ?? "";
        var sb = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1600 900\" font-family=\"Inter, Segoe UI, sans-serif\"><rect width=\"1600\" height=\"900\" fill=\"#FFFFFF\"/>\n");
        if (s.Title.Length > 0) sb.Append($"<text x=\"800\" y=\"70\" text-anchor=\"middle\" font-size=\"46\" font-weight=\"700\" fill=\"#14181F\">{E(s.Title)}</text>\n");
        foreach (var p in s.Objects.SelectMany(o => o.Prims))
        {
            var points = string.Join(' ', p.Points.Select(q => N(q.X) + "," + N(q.Y)));
            if (p.Text == null)
            {
                if (p.Highlight) sb.Append($"<polyline points=\"{points}\" fill=\"none\" stroke=\"#FFD84D\" stroke-width=\"{N(p.Width + 14)}\" stroke-linecap=\"round\"/>\n");
                sb.Append($"<polyline points=\"{points}\" fill=\"none\" stroke=\"{Colour(p.Color)}\" stroke-width=\"{N(p.Width)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>\n");
            }
            else
            {
                var at = p.Points[0];
                if (p.Highlight) sb.Append($"<rect x=\"{N(at.X - p.Text.Length * p.Size * 0.3 - 8)}\" y=\"{N(at.Y - p.Size * 0.65)}\" width=\"{N(p.Text.Length * p.Size * 0.6 + 16)}\" height=\"{N(p.Size * 1.3)}\" rx=\"8\" fill=\"#FFD84D\"/>\n");
                sb.Append($"<text x=\"{N(at.X)}\" y=\"{N(at.Y + p.Size * 0.35)}\" text-anchor=\"middle\" font-size=\"{N(p.Size)}\" fill=\"{Colour(p.Color)}\">{E(p.Text)}</text>\n");
            }
        }
        if (s.Caption.Length > 0) sb.Append($"<text x=\"800\" y=\"862\" text-anchor=\"middle\" font-size=\"32\" fill=\"#0B7A75\">{E(s.Caption)}</text>\n");
        return sb.Append("</svg>\n").ToString();
    }
}

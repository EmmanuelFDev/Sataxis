using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;

namespace SATAxis.Infrastructure.Batch;

public static partial class EmailTemplateRenderer
{
    [GeneratedRegex(@"^\d+px$", RegexOptions.CultureInvariant)]
    private static partial Regex PixelStyleRegex();
    [GeneratedRegex(@"^\d+(\.\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex LineHeightStyleRegex();

    private static Dictionary<string, string> PresentationStyles(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in WebUtility.HtmlDecode(StyleRegex().Match(text).Groups["style"].Value).Split(';'))
        {
            var pair = declaration.Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2) continue;
            var property = pair[0].ToLowerInvariant();
            var value = pair[1].ToLowerInvariant();
            string? normalized = null;
            if (property == "text-align" && value is "left" or "center" or "right" or "justify") normalized = value;
            else if (property is "font-size" or "margin-top" or "margin-bottom" && PixelStyleRegex().IsMatch(value)
                && int.TryParse(value[..^2], out var pixels)
                && (property == "font-size" ? pixels is >= 9 and <= 36 : pixels is >= 0 and <= 48)) normalized = $"{pixels}px";
            else if (property == "line-height" && LineHeightStyleRegex().IsMatch(value)
                && decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var height)
                && height is >= 1 and <= 2) normalized = height.ToString("0.##", CultureInfo.InvariantCulture);
            else if (property == "font-weight" && value is "normal" or "bold" or "400" or "700") normalized = value;
            else if (property == "font-style" && value is "normal" or "italic") normalized = value;
            else if (property == "text-decoration" && value is "none" or "underline") normalized = value;
            else if (property == "font-family") normalized = value.Replace(" ", "").Replace("'", "").Replace("\"", "") switch
            {
                "arial,helvetica,sans-serif" => "Arial,Helvetica,sans-serif",
                "georgia,serif" => "Georgia,serif",
                "couriernew,monospace" => "Courier New,monospace",
                _ => null,
            };
            if (normalized is not null) result[property] = normalized;
        }
        return result;
    }

    private static string PresentationAttribute(string text)
    {
        var styles = PresentationStyles(text);
        return styles.Count == 0 ? "" : " style=\"" + string.Join(';', styles.Select(pair => pair.Key + ":" + pair.Value)) + "\"";
    }

    /// <summary>Aplica los valores del diseño también cuando el usuario ya eligió otro atributo.</summary>
    private static string ApplyTypography(string html, bool footer = false)
    {
        var result = new StringBuilder();
        foreach (Match part in HtmlPartsRegex().Matches(html))
        {
            var text = part.Value;
            var tag = TagRegex().Match(text);
            if (!tag.Success || tag.Groups["close"].Value.Length > 0) { result.Append(text); continue; }
            var name = tag.Groups["tag"].Value.ToLowerInvariant();
            var defaults = name switch
            {
                "p" or "div" => footer ? "margin:0 0 8px;line-height:1.6" : "margin:0 0 18px;line-height:1.65",
                "h1" => "margin:0 0 20px;color:#162c46;font-size:28px;line-height:1.3",
                "h2" => "margin:0 0 20px;color:#162c46;font-size:23px;line-height:1.3",
                "h3" => "margin:26px 0 10px;color:#162c46;font-size:15px;line-height:1.65",
                "hr" => "border:0;border-top:1px solid #e2e8f0;margin:26px 0",
                "a" => "color:#1d4e89;font-weight:600;text-decoration:underline",
                _ => "",
            };
            if (defaults.Length == 0) { result.Append(text); continue; }
            var styles = defaults.Split(';').Select(item => item.Split(':', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
            foreach (var pair in PresentationStyles(text)) styles[pair.Key] = pair.Value;
            var withoutStyle = StyleRegex().Replace(text, "");
            result.Append(withoutStyle.Insert(tag.Length, " style=\"" + string.Join(';', styles.Select(pair => pair.Key + ":" + pair.Value)) + "\""));
        }
        return result.ToString();
    }
}

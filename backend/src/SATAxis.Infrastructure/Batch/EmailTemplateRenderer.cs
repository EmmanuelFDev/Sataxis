using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Batch;

/// <summary>Un único reemplazo de tokens. Los valores humanos siempre permanecen texto.</summary>
public static partial class EmailTemplateRenderer
{
    [GeneratedRegex(@"\{\{(?<key>[a-zA-Z][a-zA-Z0-9_-]*)\}\}|\{(?<key>[a-zA-Z][a-zA-Z0-9_-]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();
    [GeneratedRegex(@"<[^>]*>|[^<]+|<", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlPartsRegex();
    [GeneratedRegex(@"^<\s*(?<close>/?)\s*(?<tag>[a-zA-Z0-9]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TagRegex();
    [GeneratedRegex("\\bhref\\s*=\\s*(?:\"(?<url>[^\"]*)\"|'(?<url>[^']*)'|(?<url>[^\\s>]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HrefRegex();
    [GeneratedRegex("\\bstyle\\s*=\\s*(?:\"(?<style>[^\"]*)\"|'(?<style>[^']*)')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StyleRegex();
    [GeneratedRegex("\\b(?<name>src|alt|width)\\s*=\\s*(?:\"(?<value>[^\"]*)\"|'(?<value>[^']*)'|(?<value>[^\\s>]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImageAttributeRegex();
    [GeneratedRegex(@"^\s*<(p|div|span|img|strong|b|em|i|u|a|br|h[1-3]|ul|ol|li|hr|blockquote)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RichFooterRegex();
    private static readonly HashSet<string> AllowedTags = ["p", "br", "strong", "b", "em", "i", "u", "s", "ul", "ol", "li", "a", "img", "blockquote", "h1", "h2", "h3", "hr", "table", "thead", "tbody", "tr", "th", "td", "div", "span"];

    public static string NormalizeFooter(string footer) => RichFooterRegex().IsMatch(footer) ? Sanitize(footer) : footer;
    public static string FooterHtml(string footer) => string.IsNullOrWhiteSpace(footer) ? "" : RichFooterRegex().IsMatch(footer) ? Sanitize(footer)
        : "<p>" + WebUtility.HtmlEncode(footer).Replace("\r\n", "\n").Replace("\n", "<br />") + "</p>";

    public static void Validate(string template, IReadOnlySet<string> allowed)
    {
        foreach (Match match in TokenRegex().Matches(template))
            if (!allowed.Contains(match.Groups["key"].Value))
                throw new InvalidOperationException($"La variable {{{match.Groups["key"].Value}}} no está disponible para esta plantilla de correo.");
    }

    public static string Subject(string template, IReadOnlyDictionary<string, string> values)
    {
        var subject = Replace(template, values, false);
        if (subject.Any(char.IsControl))
            throw new InvalidOperationException("El asunto del correo no admite caracteres de control ni saltos de línea.");
        return subject;
    }

    public static string Html(string template, IReadOnlyDictionary<string, string> values)
        => Sanitize(Replace(template, values, true));

    /// <summary>Marco fijo de presentación. El contenido se sanea antes de incorporar estilos propios.</summary>
    public static string Document(string body, string footer)
    {
        var content = ApplyTypography(Sanitize(body));
        var signature = string.IsNullOrWhiteSpace(footer) ? "" : ApplyTypography(FooterHtml(footer), footer: true);
        return "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\" /><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" /></head>"
            + "<body style=\"margin:0;padding:24px 12px;background:#f3f5f8;color:#334155;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:1.65;\">"
            + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\">"
            + "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:640px;background:#ffffff;border:1px solid #e2e8f0;border-radius:12px;\">"
            + "<tr><td style=\"padding:24px 28px;border-bottom:3px solid #1d4e89;color:#162c46;font-size:19px;font-weight:700;letter-spacing:0.4px;\">SATAxis</td></tr>"
            + "<tr><td style=\"padding:28px;overflow-wrap:anywhere;word-break:break-word;\">" + content + "</td></tr>"
            + (signature.Length == 0 ? "" : "<tr><td style=\"padding:18px 28px;background:#f8fafc;border-top:1px solid #e2e8f0;color:#64748b;font-size:12px;line-height:1.6;\">" + signature + "</td></tr>")
            + "</table></td></tr></table></body></html>";
    }

    public static string WithDetailLink(string body, string detailUrl)
    {
        if (!Uri.TryCreate(detailUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0)
            throw new InvalidOperationException("El enlace del aviso no es una URL HTTP(S) válida de SATAxis.");
        var encoded = WebUtility.HtmlEncode(uri.AbsoluteUri);
        return body.Contains("href=\"" + encoded + "\"", StringComparison.Ordinal) ? body
            : body + "<p><a href=\"" + encoded + "\" rel=\"noopener noreferrer\">Abrir aviso en SATAxis</a></p>";
    }

    private static string Replace(string template, IReadOnlyDictionary<string, string> values, bool html)
    {
        var variables = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        return TokenRegex().Replace(template, match =>
        {
            var key = match.Groups["key"].Value;
            if (!variables.TryGetValue(key, out var value))
                throw new InvalidOperationException($"Falta el valor de la variable {{{key}}} para preparar el correo.");
            return html ? WebUtility.HtmlEncode(value ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "<br />") : value ?? string.Empty;
        });
    }

    /// <summary>Reconstruye sólo etiquetas de presentación y enlaces HTTP(S), sin atributos ejecutables.</summary>
    public static string Sanitize(string html)
    {
        var result = new StringBuilder();
        var imageCount = 0;
        foreach (Match part in HtmlPartsRegex().Matches(html))
        {
            var text = part.Value;
            if (!text.StartsWith('<'))
            {
                result.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(text)));
                continue;
            }
            var tag = TagRegex().Match(text);
            if (!tag.Success) continue;
            var name = tag.Groups["tag"].Value.ToLowerInvariant();
            if (!AllowedTags.Contains(name)) continue;
            if (tag.Groups["close"].Value.Length > 0)
            {
                if (name is not ("br" or "hr" or "img")) result.Append("</").Append(name).Append('>');
                continue;
            }
            if (name == "img")
            {
                if (++imageCount > 4) throw new InvalidOperationException("Se admiten hasta cuatro imágenes por cuerpo o pie de correo.");
                var attributes = ImageAttributeRegex().Matches(text).Cast<Match>().GroupBy(x => x.Groups["name"].Value, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(x => x.Key, x => WebUtility.HtmlDecode(x.First().Groups["value"].Value), StringComparer.OrdinalIgnoreCase);
                var image = EmailInlineImages.Parse(attributes.GetValueOrDefault("src", ""));
                var width = int.TryParse(attributes.GetValueOrDefault("width"), out var requested) && requested is > 0 and <= 560
                    ? Math.Min(requested, image.Width) : Math.Min(560, image.Width);
                result.Append("<img src=\"").Append(image.Source).Append("\" alt=\"")
                    .Append(WebUtility.HtmlEncode(attributes.GetValueOrDefault("alt", "Imagen del mensaje")))
                    .Append("\" width=\"").Append(width).Append("\" style=\"max-width:100%;height:auto;\" />");
            }
            else if (name == "a")
            {
                var href = HrefRegex().Match(text);
                var value = WebUtility.HtmlDecode(href.Groups["url"].Value);
                if (value.Equals("{detailUrl}", StringComparison.OrdinalIgnoreCase) || value.Equals("{{detailUrl}}", StringComparison.OrdinalIgnoreCase))
                    result.Append("<a").Append(PresentationAttribute(text)).Append(" href=\"").Append(value).Append("\">");
                else if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && string.IsNullOrEmpty(uri.UserInfo))
                    result.Append("<a").Append(PresentationAttribute(text)).Append(" href=\"").Append(WebUtility.HtmlEncode(uri.AbsoluteUri)).Append("\" rel=\"noopener noreferrer\">");
                else result.Append("<a>");
            }
            else
            {
                result.Append('<').Append(name);
                result.Append(PresentationAttribute(text));
                result.Append(name is "br" or "hr" ? " />" : ">");
            }
        }
        return result.ToString();
    }
}

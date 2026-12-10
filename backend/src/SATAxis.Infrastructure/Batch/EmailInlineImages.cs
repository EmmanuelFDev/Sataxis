using System.Buffers.Binary;
using System.Net.Mail;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Batch;

/// <summary>Imágenes propias de la plantilla, sin descargas externas durante el envío.</summary>
public static partial class EmailInlineImages
{
    public const int MaximumFieldLength = 2_000_000;
    public const int MaximumImageBytes = 1_048_576;
    public const int MaximumDimension = 4096;
    [GeneratedRegex("src=\"(?<source>data:image/[^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SourceRegex();

    public sealed record Image(string Source, string MediaType, byte[] Bytes, int Width, int Height);

    public static Image Parse(string source)
    {
        var comma = source.IndexOf(',');
        if (comma < 0 || comma > 40 || source.Length > (MaximumImageBytes + 2) / 3 * 4 + 40)
            throw Invalid();
        var mediaType = source[..comma].ToLowerInvariant() switch
        {
            "data:image/png;base64" => "image/png",
            "data:image/jpeg;base64" => "image/jpeg",
            _ => throw Invalid()
        };
        byte[] bytes;
        try { bytes = Convert.FromBase64String(source[(comma + 1)..]); }
        catch (FormatException) { throw Invalid(); }
        if (bytes.Length is 0 or > MaximumImageBytes) throw Invalid();
        var (width, height) = Dimensions(bytes, mediaType);
        if (width is < 1 or > MaximumDimension || height is < 1 or > MaximumDimension) throw Invalid();
        return new($"data:{mediaType};base64,{Convert.ToBase64String(bytes)}", mediaType, bytes, width, height);
    }

    private static (int Width, int Height) Dimensions(byte[] bytes, string mediaType)
    {
        if (mediaType == "image/png" && bytes.Length >= 45
            && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)
            && bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8))
            return (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        if (mediaType == "image/jpeg" && bytes.Length > 8 && bytes[0] == 255 && bytes[1] == 216
            && bytes[^2] == 255 && bytes[^1] == 217)
        {
            for (var position = 2; position + 4 < bytes.Length;)
            {
                if (bytes[position++] != 255) throw Invalid();
                while (position < bytes.Length && bytes[position] == 255) position++;
                if (position >= bytes.Length) break;
                var marker = bytes[position++];
                if (marker is 216 or 217 or >= 208 and <= 215) continue;
                if (position + 2 > bytes.Length) break;
                var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position, 2));
                if (length < 2 || position + length > bytes.Length) break;
                if (marker is 192 or 193 or 194 or 195 or 197 or 198 or 199 or 201 or 202 or 203 or 205 or 206 or 207)
                {
                    if (length < 8) break;
                    return (BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position + 5, 2)), BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position + 3, 2)));
                }
                if (marker == 218) break;
                position += length;
            }
        }
        throw Invalid();
    }

    public static void Apply(MailMessage mail, string html)
    {
        var images = new Dictionary<string, Image>();
        var body = SourceRegex().Replace(html, match =>
        {
            var image = Parse(match.Groups["source"].Value);
            var id = Convert.ToHexString(SHA256.HashData(image.Bytes)).ToLowerInvariant() + "@imagenes.sataxis";
            images.TryAdd(id, image);
            return "src=\"cid:" + id + "\"";
        });
        if (images.Count == 0) { mail.Body = html; return; }
        var view = AlternateView.CreateAlternateViewFromString(body, Encoding.UTF8, MediaTypeNames.Text.Html);
        try
        {
            foreach (var (id, image) in images)
                view.LinkedResources.Add(new LinkedResource(new MemoryStream(image.Bytes), image.MediaType)
                { ContentId = id, TransferEncoding = TransferEncoding.Base64 });
            mail.AlternateViews.Add(view);
        }
        catch { view.Dispose(); throw; }
    }

    private static InvalidOperationException Invalid() => new("La imagen debe ser PNG o JPG válida, de hasta 1 MB y 4096 × 4096 píxeles.");
}

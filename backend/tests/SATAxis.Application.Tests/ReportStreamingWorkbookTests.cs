using System.IO.Compression;
using System.Xml.Linq;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportStreamingWorkbookTests
{
    [Theory]
    [InlineData("PLATFORM_CHANGE_EVIDENCE")]
    [InlineData("LIST_PERSONS")]
    public async Task StreamingPreservesSheetsCellTypesStylesWidthsAndCompleteValues(string code)
    {
        var zone = TimeZoneInfo.Utc;
        var presenter = new ReportValuePresenter();
        string[] columns = ["fecha", "persona", "mensaje"];
        Dictionary<string, string>[] rows =
        [
            new() { ["fecha"] = "2026-11-01 10:00:00 +00:00", ["persona"] = "Ángela", ["mensaje"] = "Texto <largo>\nsegunda línea & contenido" },
            new() { ["fecha"] = "—", ["persona"] = "Benítez", ["mensaje"] = new string('x', 80) },
            new() { ["fecha"] = "—", ["persona"] = "Ámbito", ["mensaje"] = string.Concat(Enumerable.Repeat("ñ😀<&>\n", 4500)) }
        ];
        var presented = rows.Select(row => presenter.PresentRow(code, row, columns, zone)
            .ToDictionary(pair => pair.Key, pair => pair.Value)).ToArray();
        var kpis = new Dictionary<string, string> { ["Filas"] = "3" };
        string Title(string column) => presenter.Column(code, column).Label;
        string Present(string column, string value) => presenter.Present(code, column, value, zone);
        var before = ReportWorkbookBuilder.BuildBase64(code, "Reporte", rows, presented, columns, kpis,
            null, null, Title, Present, zone);
        using var baseline = new MemoryStream(Convert.FromBase64String(before["base64:".Length..]));
        using var current = new MemoryStream();
        await ReportWorkbookBuilder.WriteSimpleAsync(current, code, "Reporte", Read(rows), columns, kpis,
            null, null, Title, Present, zone, CancellationToken.None);
        current.Position = 0;
        var expected = ReadParts(baseline);
        var actual = ReadParts(current);
        Assert.Equal(expected.Length, actual.Length);
        for (var index = 0; index < expected.Length; index++)
            Assert.True(expected[index] == actual[index], $"Parte esperada\n{expected[index]}\nParte obtenida\n{actual[index]}");
    }

    [Fact]
    public async Task StreamingRejectsOversizedCellsWithoutTruncatingTheirContents()
    {
        using var output = new MemoryStream();
        Dictionary<string, string>[] rows = [new() { ["mensaje"] = new string('x', 32768) }];
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ReportWorkbookBuilder.WriteSimpleAsync(
            output, "AUD_ACTIVITY", "Reporte", Read(rows), ["mensaje"], new Dictionary<string, string>(), null, null,
            column => column, (_, value) => value, TimeZoneInfo.Utc, CancellationToken.None));
        Assert.Contains("CSV", error.Message);
        Assert.Equal(0, output.Length);
    }

    private static async IAsyncEnumerable<Dictionary<string, string>> Read(IEnumerable<Dictionary<string, string>> rows)
    {
        foreach (var row in rows)
        {
            await Task.Yield();
            yield return row;
        }
    }

    private static string[] ReadParts(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return archive.Entries.OrderBy(entry => entry.FullName, StringComparer.Ordinal).Select(entry =>
        {
            using var input = entry.Open();
            var xml = XDocument.Load(input);
            foreach (var generated in xml.Descendants(ns + "row").Where(row =>
                         row.Elements(ns + "c").FirstOrDefault()?.Value.StartsWith("Generado (", StringComparison.Ordinal) == true).ToArray()) generated.Remove();
            foreach (var attribute in xml.Descendants().Attributes().Where(attribute => attribute.IsNamespaceDeclaration).ToArray()) attribute.Remove();
            return entry.FullName + "\n" + xml.ToString(SaveOptions.DisableFormatting);
        }).ToArray();
    }
}

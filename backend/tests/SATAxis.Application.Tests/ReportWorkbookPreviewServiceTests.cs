using Microsoft.Extensions.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportWorkbookPreviewServiceTests
{
    [Fact]
    public async Task RejectsLargeSharedStringsBeforeTheWorkbookReaderCanCacheThem()
    {
        using var content = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(content, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var strings = archive.CreateEntry("xl/sharedStrings.xml").Open())
        {
            var block = new byte[8192];
            for (var index = 0; index < 2049; index++) await strings.WriteAsync(block);
        }
        var run = new ReportRun { Content = "base64:" + Convert.ToBase64String(content.ToArray()), Format = "EXCEL" };
        var store = new ReportArtifactStore(new ConfigurationBuilder().Build());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 1, 25));
        Assert.Contains("capacidad de metadatos", error.Message);
    }

    [Fact]
    public async Task ReadsTheStoredWorkbookAcrossSheetsAndPages()
    {
        var root = Path.Combine(Path.GetTempPath(), "sataxis-report-preview", Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root })
                .Build();
            var store = new ReportArtifactStore(configuration);
            var sourceRows = new List<Dictionary<string, string>>
            {
                new() { ["persona"] = "Ana" },
                new() { ["persona"] = "Beto" }
            };
            var content = ReportWorkbookBuilder.BuildBase64(
                "ORG_STRUCTURE", "Organización", sourceRows, sourceRows, ["persona"],
                new Dictionary<string, string>(), null, null, value => value,
                (_, value) => value, TimeZoneInfo.Utc);
            var reference = await store.WriteAsync(Guid.NewGuid(), "EXCEL", content);
            var service = new ReportWorkbookPreviewService(store);
            var run = new ReportRun { Content = reference, Format = "EXCEL", Status = "Completed" };

            var first = await service.ReadAsync(run, 1, 1, 2);
            var second = await service.ReadAsync(run, 1, 2, 2);
            Assert.Equal(["Resumen", "Resultados"], first.SheetNames);
            Assert.Equal(3, first.Total);
            Assert.Equal("persona", first.Rows[0][0]);
            Assert.Equal("Ana", first.Rows[1][0]);
            Assert.Equal("Beto", second.Rows[0][0]);

            run.Content = content;
            var legacy = await service.ReadAsync(run, 1, 1, 3);
            Assert.Equal("Beto", legacy.Rows[2][0]);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

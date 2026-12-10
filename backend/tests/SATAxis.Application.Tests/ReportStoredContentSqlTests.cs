using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportStoredContentSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeStoredFilesKeepMetadataSmallAndDownloadTheirCompleteOriginalBytes(bool binary)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var bytes = binary ? Enumerable.Range(0, 2_100_002).Select(index => (byte)(index % 251)).ToArray()
            : Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("á;Texto completo 😊\r\n", 180_000)));
        var row = new ReportRun { RunNumber = "STORED-CONTENT", ReportCode = "AUD_ACTIVITY", Format = binary ? "EXCEL" : "CSV",
            Status = "Completed", ContentType = binary ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "text/csv",
            Content = binary ? "base64:" + Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks) : Encoding.UTF8.GetString(bytes),
            PdfSnapshotJson = new string('x', 17_000_000) };
        db.Add(row); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db);
        var metadata = await service.GetRunAsync(row.PublicId);
        Assert.NotNull(metadata); Assert.Equal("database:" + row.PublicId.ToString("D"), metadata.Content);
        Assert.Empty(metadata.PdfSnapshotJson);
        await using (var stream = await service.OpenRunContentAsync(row.PublicId))
        {
            Assert.NotNull(stream); Assert.False(stream.CanSeek);
            Assert.Equal(bytes.LongLength, stream.Length);
            Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(stream));
        }
        // El cierre del archivo libera lector/comando/conexión del pedido.
        Assert.Equal(1, await db.ReportRuns.CountAsync());
    }
}

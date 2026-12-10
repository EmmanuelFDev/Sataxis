using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ReportExportCapacityTests
{
    [Fact]
    public void DocumentFormatsRemainAvailableAtTheConfiguredBoundary()
    {
        var capacity = ReportExportCapacity.Evaluate(
            ReportExportCapacity.MaximumDocumentRows,
            ReportExportCapacity.MaximumPdfColumns);

        Assert.False(capacity.BulkOnly);
        Assert.Contains("PDF", capacity.AvailableFormats);
        Assert.Contains("EXCEL", capacity.AvailableFormats);
        Assert.Empty(capacity.Message);
    }

    [Theory]
    [InlineData(5_001, 1)]
    public void LargeReportsOnlyExposeBulkFormats(int rowCount, int columnCount)
    {
        var capacity = ReportExportCapacity.Evaluate(rowCount, columnCount);

        Assert.True(capacity.BulkOnly);
        Assert.Equal(["EXCEL", "CSV"], capacity.AvailableFormats);
        Assert.Contains("sólo están disponibles Excel o CSV", capacity.Message);
    }

    [Theory]
    [InlineData("EXCEL")]
    [InlineData("csv")]
    public void BulkFormatsRemainAvailableForLargeReports(string format)
    {
        var exception = Record.Exception(() =>
            ReportExportCapacity.EnsureAvailable(format, 38_749, 1));

        Assert.Null(exception);
    }

    [Fact]
    public void WideReportsDisableOnlyPdfAndPreferExcel()
    {
        var capacity = ReportExportCapacity.Evaluate(194, ReportExportCapacity.MaximumPdfColumns + 1);

        Assert.True(capacity.BulkOnly);
        Assert.Equal(["EXCEL", "HTML", "CSV", "JSON", "TXT"], capacity.AvailableFormats);
        Assert.DoesNotContain("PDF", capacity.AvailableFormats);
        Assert.Contains("El formato PDF admite hasta 12", capacity.Message);
        Assert.DoesNotContain("se seleccionó", capacity.Message);
        Assert.Equal(ReportExportCapacity.MaximumPdfColumns, capacity.MaximumPdfColumns);
    }

    [Theory]
    [InlineData("EXCEL")]
    [InlineData("HTML")]
    [InlineData("CSV")]
    [InlineData("JSON")]
    [InlineData("TXT")]
    public void NonPdfFormatsRemainAvailableForWideReports(string format)
    {
        var exception = Record.Exception(() =>
            ReportExportCapacity.EnsureAvailable(format, 194, ReportExportCapacity.MaximumPdfColumns + 1));

        Assert.Null(exception);
    }

    [Fact]
    public void WidePdfIsRejectedWithTheSpecificAction()
    {
        var exception = Assert.Throws<SataxisExecutionException>(() =>
            ReportExportCapacity.EnsureAvailable("PDF", 194, ReportExportCapacity.MaximumPdfColumns + 1));

        Assert.Equal("RPT_EXPORT_PDF_TOO_WIDE", exception.ErrorCode);
        Assert.Contains("Use Excel, HTML, CSV, JSON o Texto", exception.UserAction);
        Assert.DoesNotContain("se seleccionó", exception.Message);
    }

    [Theory]
    [InlineData(5_001, 13)]
    [InlineData(5_000, 21)]
    [InlineData(1_001, 100)]
    public void CombinedVolumeAndWidthLimitEvent194OffersOnlyFormatsTheWorkerCanGenerate(int rows, int columns)
    {
        var capacity = ReportExportCapacity.Evaluate(rows, columns);
        Assert.Equal(new[] { "EXCEL", "CSV" }, capacity.AvailableFormats);
        foreach (var format in new[] { "PDF", "HTML", "JSON", "TXT" })
        {
            var error = Assert.Throws<SataxisExecutionException>(() => ReportExportCapacity.EnsureAvailable(format, rows, columns));
            Assert.Equal("RPT_EXPORT_REQUIRES_BULK_FORMAT", error.ErrorCode);
            Assert.Contains("Excel o CSV", error.UserAction);
            Assert.DoesNotContain("HTML", error.UserAction);
            Assert.DoesNotContain("se seleccionó", error.Message);
            Assert.False(error.Retryable);
        }
        ReportExportCapacity.EnsureAvailable("EXCEL", rows, columns);
        ReportExportCapacity.EnsureAvailable("CSV", rows, columns);
    }

    [Fact]
    public void LargePdfExportIsRejectedWithAnActionableNonRetryableError()
    {
        var exception = Assert.Throws<SataxisExecutionException>(() =>
            ReportExportCapacity.EnsureAvailable("PDF", 38_749, 1));

        Assert.Equal("RPT_EXPORT_REQUIRES_BULK_FORMAT", exception.ErrorCode);
        Assert.False(exception.Retryable);
        Assert.Contains("Excel o CSV", exception.Message);
        Assert.Contains("Seleccione Excel o CSV", exception.UserAction);
    }
}

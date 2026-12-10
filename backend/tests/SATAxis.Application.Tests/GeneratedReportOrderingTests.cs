using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class GeneratedReportOrderingTests
{
    [Theory]
    [InlineData("ORG_PERSONNEL_BY_POSITION", "legajo", "20", "3")]
    [InlineData("ORG_PERSONNEL_BY_POSITION", "cuentas", "3", "20")]
    [InlineData("ORG_PERSONNEL_BY_POSITION", "alta", "2026-09-13", "2026-09-14")]
    [InlineData("EXPECTED_MODEL", "criticidad", "Alta", "Baja")]
    [InlineData("SOD_CONFLICTS", "severidad", "Crítica", "Media")]
    [InlineData("ACCESS_BY_PERSON", "ultimo_login", "2026-11-01 01:50:37 -04:00", "2026-11-01 01:10:37 -05:00")]
    [InlineData("CERT_DEVIATIONS", "detectado", "2026-11-01 01:50:37 -04:00", "2026-11-01 01:10:37 -05:00")]
    [InlineData("CERT_DEVIATIONS", "evidencia_fecha", "2026-11-01 01:50:37 -04:00", "2026-11-01 01:10:37 -05:00")]
    [InlineData("ACCESS_BY_PERSON", "evidencia_desde", "2026-11-01 01:50:37 -04:00", "2026-11-01 01:10:37 -05:00")]
    [InlineData("ACCESS_BY_TECHNICAL_PLATFORM", "esperado_calculado_al", "2026-11-01 01:50:37 -04:00", "2026-11-01 01:10:37 -05:00")]
    public void OrdersByDeclaredValueWithMissingLastStableIdsAndLimitAfterOrdering(string code, string column, string first, string second)
    {
        var rows = new List<Dictionary<string, string>>
        {
            Row("3", column, second), Row("4", column, "—"), Row("2", column, first), Row("1", column, first)
        };
        Assert.Equal(new[] { "1", "2", "3", "4" }, Apply(rows, code, column, "asc", 10).Select(row => row["__sort_id"]));
        Assert.Equal(new[] { "3", "1", "2", "4" }, Apply(rows, code, column, "desc", 10).Select(row => row["__sort_id"]));
        Assert.Equal(new[] { "1", "2" }, Apply(rows, code, column, "asc", 2).Select(row => row["__sort_id"]));
    }

    [Fact]
    public void EquivalentInstantsUseStableIdRegardlessOfTheirReceivedOffset()
    {
        var rows = new List<Dictionary<string, string>>
        {
            Row("2", "creado", "2026-09-13 01:00:37 -05:00"), Row("1", "creado", "2026-09-13 03:00:37 -03:00")
        };
        foreach (var direction in new[] { "asc", "desc" })
            Assert.Equal(new[] { "1", "2" }, Apply(rows, "ORG_STRUCTURE", "creado", direction, 10).Select(row => row["__sort_id"]));
    }

    [Fact]
    public void VerificationUsesItsCompleteSpanishLabelAndMissingLast()
    {
        var label = typeof(ReportService).GetMethod("ReportVerificationLabel", BindingFlags.NonPublic | BindingFlags.Static)!;
        string Label(string verified, string status) => (string)label.Invoke(null, new object[] { new Dictionary<string, object?> { ["Verified"] = verified, ["VerificationStatus"] = status } })!;
        Assert.Equal("Sí · Verificada", Label("True", "Verified"));
        Assert.Equal("Sí · Ejecutada", Label("True", "Executed"));
        Assert.Equal("No · Verificación fallida", Label("False", "VerificationFailed"));
        Assert.Equal("No · Prueba completada", Label("False", "DryRunCompleted"));
        Assert.Equal("No · Fallida", Label("False", "Failed"));
        Assert.Equal("No informada · Sin estado", Label("", ""));
        var rows = new List<Dictionary<string, string>> { Row("1", "verificacion", Label("", "")), Row("2", "verificacion", Label("True", "Verified")), Row("3", "verificacion", Label("False", "Failed")) };
        Assert.Equal(new[] { "3", "2", "1" }, Apply(rows, "PLATFORM_CHANGE_EVIDENCE", "verificacion", "asc", 10).Select(x => x["__sort_id"]));
        Assert.Equal(new[] { "2", "3", "1" }, Apply(rows, "PLATFORM_CHANGE_EVIDENCE", "verificacion", "desc", 10).Select(x => x["__sort_id"]));
    }

    [Theory]
    [InlineData("ACCESS_BY_PERSON", "roles")]
    [InlineData("CERT_CAMPAIGN_RESULTS", "roles_laborales")]
    [InlineData("EXPECTED_MODEL", "comando_alta")]
    [InlineData("AUD_LOGIN", "__sort_id")]
    public void DoesNotOfferAnUnapprovedCompoundOrInternalColumn(string code, string column)
    {
        var exception = Assert.Throws<TargetInvocationException>(() => Apply(new(), code, column, "asc", 10));
        Assert.IsType<ArgumentException>(exception.InnerException);
    }

    [Fact]
    public void AccessListsKeepEveryDistinctValueAndUseCommaSeparatedExportText()
    {
        var values = Enumerable.Range(1, 15).Select(index => $"Acceso {index:D2}").Concat(new[] { "Acceso 01" });
        var result = ExportValue("roles", string.Join("\u001F", values));

        Assert.Equal(15, result.Split(", ", StringSplitOptions.None).Length);
        Assert.StartsWith("Acceso 01, Acceso 02", result, StringComparison.Ordinal);
        Assert.EndsWith("Acceso 15", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Correcto", "Compliant")]
    [InlineData("Faltante", "Missing")]
    [InlineData("Excedente", "Excess")]
    [InlineData("Prohibido", "Forbidden")]
    [InlineData("Sin evidencia suficiente", "NotEvaluable")]
    [InlineData("Faltantes y excedentes", "Faltantes y excedentes")]
    [InlineData("Faltantes", "Faltantes")]
    [InlineData("Excedentes", "Excedentes")]
    public void AccessComparisonUsesSpanishOperationalLabels(string expected, string rawValue)
    {
        Assert.Equal(expected, ExportValue("comparacion_accesos", rawValue));
    }

    private static string ExportValue(string column, string rawValue)
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"report-ordering-{Guid.NewGuid():N}").Options);
        var method = typeof(ReportService).GetMethod("BuildReportContent", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        var service = new ReportService(db);
        var timeZoneField = typeof(ReportService).GetField("_reportTimeZone", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(timeZoneField);
        timeZoneField.SetValue(service, TimeZoneInfo.Utc);
        var content = Assert.IsType<string>(method.Invoke(service, new object?[]
        {
            "CERT_CAMPAIGN_RESULTS", "Resultados de certificación", "JSON",
            new List<Dictionary<string, string>> { new() { [column] = rawValue } },
            new[] { column }, new Dictionary<string, string>(), null, null
        }));
        using var document = JsonDocument.Parse(content);
        return document.RootElement.GetProperty("rows")[0].GetProperty(column).GetString()!;
    }

    private static Dictionary<string, string> Row(string id, string column, string value) => new() { ["__sort_id"] = id, [column] = value };

    private static List<Dictionary<string, string>> Apply(List<Dictionary<string, string>> rows, string code, string column, string direction, int limit)
    {
        var type = typeof(ReportService).Assembly.GetType("SATAxis.Infrastructure.Services.ReportRowOrdering", true)!;
        return (List<Dictionary<string, string>>)type.GetMethod("Apply")!.Invoke(null, new object[]
        {
            rows, new Dictionary<string, string> { ["sortBy"] = column, ["sortDir"] = direction }, limit, code
        })!;
    }
}

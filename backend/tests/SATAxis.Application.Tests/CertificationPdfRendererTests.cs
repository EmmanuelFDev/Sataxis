using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SATAxis.Application.Certification;
using SATAxis.Worker.Reports;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfRendererTests
{
    [CertificationPdfRendererFact]
    public async Task BothRenderersKeepTheirPdfContractWithBoundedProtocolOutput()
    {
        var root = RepositoryRoot();
        var directory = Path.Combine(root, "artifacts", "tests", "reportes196");
        Directory.CreateDirectory(directory);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CertificationPdf:TemplateDirectory"] = Environment.GetEnvironmentVariable("SATAXIS_TEST_PDF_TEMPLATE")
                ?? Path.Combine(root, "artifacts", "tests", "certification-pdf", "template"),
            ["CertificationPdf:BrowsersDirectory"] = Environment.GetEnvironmentVariable("SATAXIS_TEST_PDF_BROWSERS")
                ?? Path.Combine(root, "artifacts", "tests", "certification-pdf", "browsers")
        }).Build();
        using var generic = new ChromiumHtmlReportPdfRenderer(new Host(root), configuration);
        using var certification = new ChromiumCertificationPdfRenderer(new Host(root), configuration);
        var documents = new[]
        {
            (Name: "pdf-generic-bounded.pdf", Bytes: await generic.RenderAsync(
                "<!doctype html><html lang='es'><meta charset='utf-8'><body><h1>Reporte íntegro</h1><p>Usuario · Persona</p></body></html>", "America/Argentina/Buenos_Aires")),
            (Name: "pdf-certification-bounded.pdf", Bytes: await certification.RenderAsync(CertificationPdfTestDocument.Create(1, 2), default))
        };
        foreach (var document in documents)
        {
            Assert.True(document.Bytes.Length > 1000);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(document.Bytes, 0, 5));
            await File.WriteAllBytesAsync(Path.Combine(directory, document.Name), document.Bytes);
        }
    }

    [CertificationPdfRendererFact]
    public async Task ChromiumRendersAllPeopleWhenHierarchyChapterIsTemporarilyOmitted()
    {
        var root = RepositoryRoot();
        var directory = Path.Combine(root, "artifacts", "tests", "certification-pdf");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CertificationPdf:TemplateDirectory"] = Path.Combine(directory, "template"),
            ["CertificationPdf:BrowsersDirectory"] = Path.Combine(directory, "browsers")
        }).Build();
        using var renderer = new ChromiumCertificationPdfRenderer(new Host(root), configuration);
        var document = CertificationPdfTestDocument.Create(196, 8);
        var seed = document.Data.Hierarchy[^1];
        var hierarchy = Enumerable.Range(1, 14000).Select(index => new CertificationHierarchyPdfRow(2,
            $"Dirección de Operaciones > Experiencia de Clientes > Organización de validación de volumen > Aplicación de prueba > Nodo {index:00000}",
            seed.Node with { Key = $"volumen-{index}", Code = $"VOL-{index:00000}", Name = $"Nodo de jerarquía {index:00000}" })).ToArray();
        document = document with { Data = document.Data with { Hierarchy = hierarchy } };
        var pdf = await renderer.RenderAsync(document, default);
        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        await File.WriteAllBytesAsync(Path.Combine(directory, "certificacion-volumen.pdf"), pdf);
        await File.WriteAllTextAsync(Path.Combine(directory, "certificacion-volumen.json"),
            JsonSerializer.Serialize(document, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [CertificationPdfRendererFact]
    public async Task ChromiumRendersCompletePartialAndLargeDocumentsWithThePackagedTemplate()
    {
        var root = RepositoryRoot();
        var directory = Path.Combine(root, "artifacts", "tests", "certification-pdf");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CertificationPdf:TemplateDirectory"] = Path.Combine(directory, "template"),
            ["CertificationPdf:BrowsersDirectory"] = Path.Combine(directory, "browsers")
        }).Build();
        using var renderer = new ChromiumCertificationPdfRenderer(new Host(root), configuration);
        foreach (var scenario in new[] { ("completa", 1, 2, false), ("parcial", 1, 2, true), ("grande", 12, 14, true), ("seleccion", 1, 2, true) })
        {
            var document = CertificationPdfTestDocument.Create(scenario.Item2, scenario.Item3, scenario.Item4);
            if (scenario.Item1 == "seleccion")
                document = document with { Sections = new CertificationPdfSections(true, false, false, false, false, true, false) };
            var pdf = await renderer.RenderAsync(document, default);
            Assert.True(pdf.Length > 1000);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
            await File.WriteAllBytesAsync(Path.Combine(directory, $"certificacion-{scenario.Item1}.pdf"), pdf);
            await File.WriteAllTextAsync(Path.Combine(directory, $"certificacion-{scenario.Item1}.json"),
                JsonSerializer.Serialize(document, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }
    }

    [Fact]
    public async Task MissingTemplateFailsWithAnOperationalMessageBeforeOpeningTheBrowser()
    {
        using var renderer = new ChromiumCertificationPdfRenderer(new Host(Path.GetTempPath()), new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["CertificationPdf:TemplateDirectory"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) }).Build());
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => renderer.RenderAsync(CertificationPdfTestDocument.Create(), default));
        Assert.Contains("plantilla", exception.Message);
    }
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "frontend", "certification-pdf.html"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz de SATAxis para la prueba PDF.");
    }
    private sealed class Host(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Prueba";
        public string ApplicationName { get; set; } = "SATAxis.Worker";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

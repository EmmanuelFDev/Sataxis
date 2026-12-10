using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessEmailTemplateTests
{
    private const string Pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jL1sAAAAASUVORK5CYII=";

    [Fact]
    public async Task CleanInstallKeepsTheProfessionalDefaultsWithoutImages()
    {
        await using var db = BusinessEmailDeliveryTests.CreateDb();
        await SeedData.EnsureBusinessEmailTemplatesAsync(db, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default);
        foreach (var definition in EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Report, EmailTemplateCatalog.Campaign]))
        {
            var stored = await db.SystemParameters.SingleAsync(x => x.Key == definition.BodyParameter);
            Assert.Equal(definition.DefaultBody, stored.Value); Assert.Contains("<h2>", stored.Value);
            Assert.DoesNotContain("<img", stored.Value); Assert.DoesNotContain("data:image", stored.Value);
        }
    }

    [Fact]
    public void EmbeddedImagesSurvivePreviewAndBecomeOneReusableCidResourceForDelivery()
    {
        var image = $"<img src=\"{Pixel}\" alt=\"Marca\" width=\"1\" onerror=\"alert(1)\" />";
        var preview = EmailTemplatePreviewRenderer.Render(new("RequestApproved", "Solicitud", "<p>Revisar</p>" + image,
            "<p>Pie institucional</p>" + image, "https://sataxis.example"));
        Assert.Contains(Pixel, preview.Body); Assert.DoesNotContain("onerror", preview.Body);
        using var mail = new System.Net.Mail.MailMessage { IsBodyHtml = true };
        EmailInlineImages.Apply(mail, preview.Body);
        var view = Assert.Single(mail.AlternateViews);
        var resource = Assert.Single(view.LinkedResources);
        Assert.Equal("image/png", resource.ContentType.MediaType);
        using var reader = new StreamReader(view.ContentStream, leaveOpen: true);
        var html = reader.ReadToEnd();
        Assert.DoesNotContain("data:image", html);
        Assert.Equal(2, html.Split("cid:" + resource.ContentId, StringSplitOptions.None).Length - 1);
        Assert.Contains("Pie institucional", html);
    }

    [Theory]
    [InlineData("https://externo.test/logo.png")]
    [InlineData("data:image/svg+xml;base64,PHN2Zy8+")]
    [InlineData("data:image/png;base64,aW52YWxpZG8=")]
    public void ImageValidationRejectsRemoteActiveOrInvalidContent(string source)
        => Assert.Throws<InvalidOperationException>(() => EmailTemplateRenderer.Sanitize($"<img src=\"{source}\" />"));
    [Fact]
    public async Task SeedUpgradesOnlyThePreviousDefaultAndPreservesCustomizedBodiesAndSmtp()
    {
        await using var db = BusinessEmailDeliveryTests.CreateDb();
        var defaults = EmailTemplateCatalog.Business.ToArray();
        db.SystemParameters.AddRange(
            new SystemParameter { Key = defaults[0].BodyParameter, Value = EmailTemplateCatalog.PreviousDefaultBody },
            new SystemParameter { Key = defaults[1].BodyParameter, Value = "<p>Contenido personalizado {message}</p>" },
            new SystemParameter { Key = "MailEnabled", Value = "true" },
            new SystemParameter { Key = "MailSmtpHost", Value = "relay.example.test" });
        await db.SaveChangesAsync();
        await SeedData.EnsureBusinessEmailTemplatesAsync(db, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default);
        Assert.Equal(defaults[0].DefaultBody, (await db.SystemParameters.SingleAsync(x => x.Key == defaults[0].BodyParameter)).Value);
        Assert.Equal("<p>Contenido personalizado {message}</p>", (await db.SystemParameters.SingleAsync(x => x.Key == defaults[1].BodyParameter)).Value);
        Assert.Equal("true", (await db.SystemParameters.SingleAsync(x => x.Key == "MailEnabled")).Value);
        Assert.Equal("relay.example.test", (await db.SystemParameters.SingleAsync(x => x.Key == "MailSmtpHost")).Value);
    }

    [Fact]
    public void RendererUsesOnePassAndEscapesHumanContent()
    {
        var values = new Dictionary<string, string> { ["message"] = "María <img src=x onerror=alert(1)> {result}", ["result"] = "correcto" };
        var body = EmailTemplateRenderer.Html("<p onclick='alert(1)'>{message}</p><iframe src='https://evil.test'></iframe><a href='javascript:alert(1)'>abrir</a>", values);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(values["message"]), body);
        Assert.Contains("{result}", body);
        Assert.DoesNotContain("<img", body); Assert.DoesNotContain("onclick", body); Assert.DoesNotContain("javascript:", body);
        Assert.DoesNotContain("iframe", body);
        Assert.Equal("correcto correcto", EmailTemplateRenderer.Subject("{result} {{RESULT}}", values));
    }

    [Fact]
    public void TemplateValidationRejectsUnknownMissingAndHeaderInjection()
    {
        Assert.Throws<InvalidOperationException>(() => EmailTemplateRenderer.Validate("{unknown}", new HashSet<string> { "message" }));
        Assert.Throws<InvalidOperationException>(() => EmailTemplateRenderer.Subject("{missing}", new Dictionary<string, string>()));
        Assert.Throws<InvalidOperationException>(() => EmailTemplateRenderer.Subject("{message}", new Dictionary<string, string> { ["message"] = "Hola\r\nBcc: otro@example.test" }));
        Assert.Throws<InvalidOperationException>(() => NotificationEmailPreparation.PublicUrl("https://user:password@example.test", "/notifications"));
        Assert.Throws<InvalidOperationException>(() => NotificationEmailPreparation.PublicUrl("https://example.test", "//evil.test"));
    }

    [Fact]
    public void EveryBusinessTemplateHasPreviewWithTheSameRendererAndAValidLink()
    {
        foreach (var template in EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Report, EmailTemplateCatalog.Campaign]))
        {
            var preview = EmailTemplatePreviewRenderer.Render(new(template.Key, template.DefaultSubject, template.DefaultBody, "Pie <institucional>", "https://sataxis.example/app"));
            Assert.DoesNotContain("{", preview.Subject); Assert.DoesNotContain("{", preview.Body);
            Assert.Contains("https://sataxis.example/app/notifications", preview.Body);
            Assert.Contains("&lt;institucional&gt;", preview.Body);
            Assert.Contains("<html lang=\"es\">", preview.Body);
            Assert.Contains("<h2 style=", preview.Body);
            Assert.Contains("<strong>", preview.Body);
            Assert.DoesNotContain("Dato de ejemplo", preview.Body);
            var stored = EmailTemplateRenderer.Sanitize(template.DefaultBody);
            Assert.Contains("href=\"{detailUrl}\"", stored);
            Assert.Equal(1, preview.Body.Split("href=\"", StringSplitOptions.None).Length - 1);
        }
    }

    [Fact]
    public void ResourceFormattingPreservesLiteralHumanTextAndMessageParagraphs()
    {
        var definition = EmailTemplateCatalog.Business.Single(x => x.Key == "ApprovalRequested");
        var values = EmailTemplateCatalog.AllowedVariables(definition).ToDictionary(x => x, _ => "");
        values["resource"] = "Ventas <script>ejecutar</script> {level}";
        values["message"] = "Primer párrafo.\r\n\r\nSegundo párrafo.";
        values["detailUrl"] = "https://sataxis.example/notifications";
        var html = EmailTemplateRenderer.Document(EmailTemplateRenderer.Html(definition.DefaultBody, values), "Pie\nSegunda línea");
        Assert.Contains("<strong>" + System.Net.WebUtility.HtmlEncode("«" + values["resource"] + "»") + "</strong>", html);
        Assert.Contains("Primer p&#225;rrafo.<br /><br />Segundo p&#225;rrafo.", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("{level}", html); // El texto del recurso nunca se interpreta como otra variable.
        Assert.Contains("Pie<br />Segunda l&#237;nea", html);
    }

    [Fact]
    public void ACustomizedBusinessBodyKeepsTheEventLinkWithoutDuplicatingItsOwnLink()
    {
        var preview = EmailTemplatePreviewRenderer.Render(new("Report", "Reporte {reference}", "<p>{message}</p>", "", "https://sataxis.example"));
        Assert.Contains("href=\"https://sataxis.example/notifications\"", preview.Body);
        Assert.Equal(preview.Body, EmailTemplateRenderer.WithDetailLink(preview.Body, "https://sataxis.example/notifications"));
    }

    [Theory]
    [InlineData("LIST_PERSONS", false)] [InlineData("list_accounts", false)]
    [InlineData("LIST_CERTIFICATION_RUNS", false)] [InlineData("CERT_CAMPAIGN_RESULTS", true)]
    [InlineData("APPROVAL_HISTORY", true)] [InlineData("EXPECTED_MODEL", true)]
    public void ExportPurposeComesFromTheEffectiveProvider(string provider, bool sends)
        => Assert.Equal(sends, ReportExportPurposes.SendsCompletionEmail(ReportService.ReportEmailPurpose(provider)));

    [Fact]
    public void InitialSchemaAndSnapshotMatchTheRuntimeEmailModel()
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer("Server=localhost;Database=NoConnectionNeeded;Integrated Security=true;TrustServerCertificate=true").Options);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(SchemaLifecycleBaselineTests.ExpectedMigrationIds, db.GetService<IMigrationsAssembly>().Migrations.Keys.ToArray());
        var entity = db.Model.FindEntityType(typeof(Notification))!;
        Assert.True(entity.GetIndexes().Single(x => x.Properties.Count == 1 && x.Properties[0].Name == nameof(Notification.DeliveryKey)).IsUnique);
        Assert.Equal(DeleteBehavior.NoAction, entity.GetForeignKeys().Single(x => x.Properties.Single().Name == nameof(Notification.ExecutionQueueItemId)).DeleteBehavior);
    }
}

using SATAxis.Application.Notifications;
using SATAxis.Infrastructure.Batch;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessEmailTypographyTests
{
    [Fact]
    public void PreviewPreservesTypographySpacingAndBaseParagraphDesignTogether()
    {
        var preview = EmailTemplatePreviewRenderer.Render(new("ApprovalLevelCompleted", "Nivel {level}",
            "<h2>Nivel {level} aprobado</h2><p style=\"text-align:center;line-height:1.8;margin-top:12px;margin-bottom:24px\"><span style=\"font-size:20px;font-family:Georgia,serif\">{resource}</span></p><hr />",
            "<p style=\"line-height:1.3\"><span style=\"font-size:11px\">Firma</span></p>", "https://sataxis.example"));
        foreach (var style in new[] { "font-size:20px", "font-family:Georgia,serif", "line-height:1.8", "margin-top:12px", "margin-bottom:24px", "text-align:center", "margin:0 0 18px", "font-size:11px" })
            Assert.Contains(style, preview.Body);
        Assert.Contains("<h2 style=", preview.Body); Assert.Contains("<hr style=", preview.Body);
        Assert.DoesNotContain("{resource}", preview.Body);
    }

    [Theory]
    [InlineData("font-size:999px")]
    [InlineData("margin-top:-1px")]
    [InlineData("line-height:calc(1 + 1)")]
    [InlineData("font-family:url(https://externo.test)")]
    [InlineData("position:fixed;background-image:url(https://externo.test)")]
    public void UnsupportedCssNeverReachesPreviewOrDelivery(string style)
    {
        var html = EmailTemplateRenderer.Sanitize($"<p style=\"{style}\">Texto</p>");
        Assert.Equal("<p>Texto</p>", html);
    }

    [Fact]
    public void RichFooterCanStartWithFormattedTextOrAListAndRemainHtml()
    {
        var footer = "<span style=\"font-size:12px;font-family:Arial,Helvetica,sans-serif\">Firma</span>";
        Assert.Equal(footer, EmailTemplateRenderer.NormalizeFooter(footer));
        Assert.Contains("<ul>", EmailTemplateRenderer.FooterHtml("<ul><li>Contacto</li></ul>"));
        Assert.DoesNotContain("&lt;span", EmailTemplateRenderer.Document("<p>Mensaje</p>", footer));
    }
}

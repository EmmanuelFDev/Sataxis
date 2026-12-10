using System.Text.Json;
using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfSectionsTests
{
    [Fact]
    public void RequestAndFrozenDocumentPreserveTheSameSectionFlags()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<CertificationRunPdfRequest>(
            """
            {"requestId":"ce4e561a-0397-462d-8805-073c657040af","sections":{"summary":false,"results":true,"deviations":false,"externalAccounts":false,"timeline":false,"evidence":true,"personDetails":false}}
            """, options)!;
        var expected = new CertificationPdfSections(false, true, false, false, false, true, false);
        Assert.Equal(expected, request.Sections);
        Assert.True(request.Sections!.HasSelection());
        var document = CertificationPdfTestDocument.Create() with { Sections = request.Sections };
        var frozen = JsonSerializer.Deserialize<CertificationRunPdfDocument>(JsonSerializer.Serialize(document, options), options)!;
        Assert.Equal(expected, frozen.Sections);
        Assert.False(new CertificationPdfSections(false, false, false, false, false, false, false).HasSelection());
        Assert.True(new CertificationPdfSections().HasSelection());
    }
}

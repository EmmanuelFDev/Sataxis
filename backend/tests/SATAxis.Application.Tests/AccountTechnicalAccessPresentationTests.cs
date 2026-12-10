using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccountTechnicalAccessPresentationTests
{
    [Theory]
    [InlineData(false, false, "Unknown")]
    [InlineData(false, true, "Missing")]
    [InlineData(true, false, "OK")]
    public void ExpectedAccessNeedsConfirmedAbsenceBeforeItCanBeCalledMissing(
        bool observedPresent, bool confirmedAbsent, string expectedClassification)
    {
        var item = ApplicationConnectorAccountRecipientAccessService.BuildCatalogAccessItem(
            "TechnicalPermission", Guid.NewGuid(), "PERM", "Permiso", true,
            observedPresent, confirmedAbsent, []);

        Assert.Equal(expectedClassification, item.Classification);
    }
}

namespace SATAxis.Application.Certification;

public sealed record CertificationPdfSections(
    bool Summary = true,
    bool Results = true,
    bool Deviations = true,
    bool ExternalAccounts = true,
    bool Timeline = true,
    bool Evidence = true,
    bool PersonDetails = true)
{
    public bool HasSelection() => Summary || Results || Deviations || ExternalAccounts || Timeline || Evidence || PersonDetails;
}

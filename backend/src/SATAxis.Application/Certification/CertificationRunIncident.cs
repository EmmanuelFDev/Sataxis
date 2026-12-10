namespace SATAxis.Application.Certification;

public sealed record CertificationRunIncident(
    Guid? PersonId,
    string PersonName,
    string EmployeeNumber,
    CertificationPersonIncident Incident,
    string NextStep,
    IReadOnlyList<Guid> ItemIds,
    IReadOnlyList<Guid> RelatedDeviationIds)
{
    public string Id => Incident.Id;
}

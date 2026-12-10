namespace SATAxis.Application.Certification;

public sealed record CertificationUnclassifiedExternalAccessView(
    string PersonName,
    string AccountName,
    string TechnicalPlatformName,
    string ConnectorName,
    string AccessCode,
    string ExternalReference,
    string Classification,
    string Id = "",
    Guid? PersonPublicId = null
);

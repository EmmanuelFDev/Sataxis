using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Application.Certification;

/// <summary>Datos completos y autorizados de la Ejecución, sin estado de paginación de la pantalla.</summary>
public sealed record CertificationRunPdfData(
    CertificationCampaignRunResult Detail,
    IReadOnlyList<CertificationPersonAccessDetail> People,
    IReadOnlyList<CertificationHierarchyPdfRow> Hierarchy,
    IReadOnlyList<CertificationUnclassifiedExternalAccessView> UnclassifiedAccesses,
    IReadOnlyList<CertificationPdfDiscoverySource> Discovery,
    bool IncludesDiscovery);

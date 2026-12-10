using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Application.Certification;

public sealed record CertificationPdfDiscoverySource(
    AccountDiscoveryExecutionView Execution,
    IReadOnlyList<AccountDiscoveryObservationView> Observations);

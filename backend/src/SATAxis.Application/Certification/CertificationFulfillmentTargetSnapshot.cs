using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationFulfillmentTargetSnapshot(
    string TargetKind,
    long? TargetId,
    string Code,
    string Name,
    CertificationQueryOperationSnapshot? QueryOperation
);

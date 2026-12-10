namespace SATAxis.Application.Operations;

public sealed record ResponsibleRow(
    string Id,
    string Scope,
    Guid ObjectId,
    string ObjectName,
    string ObjectCode,
    string TechnicalPlatformName,
    string OwnerField,
    string Responsibility,
    Guid? PersonId,
    string PersonName,
    string PersonEmail,
    string Criticality,
    string Status,
    bool HasOwner,
    byte[] RowVersion
);

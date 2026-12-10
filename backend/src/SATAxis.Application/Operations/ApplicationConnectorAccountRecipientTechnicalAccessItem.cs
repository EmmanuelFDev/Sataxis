namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientTechnicalAccessItem(
    string AccessType,
    Guid AccessId,
    string Code,
    string Name,
    bool Expected,
    bool Desired,
    bool Observed,
    string Classification,
    IReadOnlyList<string> Origins
);

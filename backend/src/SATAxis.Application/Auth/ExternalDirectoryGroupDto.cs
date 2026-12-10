namespace SATAxis.Application.Auth;

public sealed record ExternalDirectoryGroupDto(
    string Name,
    string DistinguishedName,
    string SecurityIdentifier,
    string ExternalKey
);

namespace SATAxis.Application.Auth;

public sealed record ExternalDirectoryLoginResult(
    bool Succeeded,
    string Username,
    string Email,
    string DisplayName,
    string Domain,
    string DistinguishedName,
    string ObjectId,
    string SecurityIdentifier,
    IReadOnlyList<ExternalDirectoryGroupDto> Groups,
    string Error = ""
);

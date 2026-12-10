namespace SATAxis.Application.Configuration;

public sealed record ExternalDirectoryConnectionOptionDto(
    Guid Id, string Code, string Name, string Server, int Port, bool UseSsl,
    string AuthenticationType, string Domain, bool CredentialConfigured);

using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record ExternalDirectoryStatusDto(
    bool Enabled,
    bool Configured,
    string Provider,
    string Server,
    int Port,
    bool UseSsl,
    string DefaultDomain,
    string SearchBaseDn,
    bool BindCredentialConfigured,
    bool ResolveGroups,
    bool AutoProvisionUsers,
    Guid? TechnicalConnectionId = null,
    string ConnectionCode = "",
    string ConnectionName = ""
);

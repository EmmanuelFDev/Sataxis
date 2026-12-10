using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record ProcessIdentityStatusDto(
    bool Configured,
    string Status,
    string SqlAuthMode,
    string SqlUser,
    string SqlCredentialSource,
    string SqlCredentialReference,
    string ApiIdentityMode,
    string ApiUser,
    string WorkerIdentityMode,
    string WorkerUser,
    bool CredentialProviderEnabled,
    string CredentialProvider,
    string CredentialProviderEndpoint,
    string CredentialProviderVault,
    string CredentialProviderStorageMode,
    string CredentialProviderAdapterPath,
    string ReceiptPath,
    DateTimeOffset? LastChangedAt,
    string MaintenanceToolPath,
    bool RuntimeDdlAllowed,
    string SchemaAuthority
);

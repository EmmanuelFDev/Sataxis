namespace SATAxis.Infrastructure.Services;

internal sealed record SqlNativeAccessObservation(
    string AccountName,
    string AccountIdentity,
    string ResourceName,
    string ResourceIdentity,
    string DirectState,
    bool DirectPresent,
    bool InheritedPresent,
    bool? EffectivePresent,
    string EffectiveMessage,
    bool HasColumnPermissions,
    string[] ViaRoles);

using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Simulación local. No acredita identidad estable, concurrencia, escritura ni acceso efectivo.</summary>
public sealed record SapRoleChangePlan(
    SapRoleChangeRequest Request,
    bool Success,
    bool RequiresChange,
    string ErrorCode,
    string Message,
    IReadOnlyList<SapRoleAssignment> Before,
    IReadOnlyList<SapRoleAssignment> After)
{
    public bool PreviewOnly => true;
    public bool CanExecute => false;
    public SapRoleChangePrecondition? ObservedState { get; init; }
    public string CompositionFingerprint { get; init; } = "";
    // El plan nunca autoriza por sí mismo una ejecución. El escritor optimista coordina y verifica aparte.
    public IReadOnlyList<string> ExecutionBlockers => Array.AsReadOnly(new[] { "PreviewOnly" });
    public IReadOnlyList<string> Limitations => Array.AsReadOnly(new[] { "AccountRecreationNotDetected", "ExternalConcurrencyNotExcluded" });
    public string TechnicalErrorType { get; init; } = "";
    public IReadOnlyList<SapReturnMessage> Returns { get; init; } = Array.Empty<SapReturnMessage>();
}

using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record EffectiveAccessGovernancePolicyDto(
    IReadOnlyList<Guid> PolicyIds,
    IReadOnlyList<string> PolicyNames,
    string EffectivePolicyName,
    int RequiredApprovalCount,
    bool RequiresEvidence,
    IReadOnlyList<ApprovalLevelDefinition>? ApprovalLevels = null
)
{
    public bool RequiresJustification => RequiredApprovalCount > 0;
    public static EffectiveAccessGovernancePolicyDto Combine(IReadOnlyCollection<EffectiveAccessGovernancePolicyDto> policies)
    {
        var applicable = policies.Where(policy => policy.PolicyIds.Count > 0).ToArray();
        if (applicable.SelectMany(policy => policy.PolicyIds).Distinct().Count() > 1)
            throw new InvalidOperationException("El cambio solicitado debe resolver una única política efectiva, sin sumar políticas de recursos asociados.");
        return applicable.FirstOrDefault() ?? new([], [], "Sin política aplicable", 0, false, []);
    }
}

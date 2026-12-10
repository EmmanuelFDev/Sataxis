namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionPolicyState(
    string ConfiguredMode, string GeneralMode, string? EffectiveMode, string Source,
    string GeneralVersion, string? Error)
{
    public bool IsValid => Error is null;
    public bool CanRetire => IsValid && EffectiveMode == AccountRecipientRetentionPolicy.Retire;
}

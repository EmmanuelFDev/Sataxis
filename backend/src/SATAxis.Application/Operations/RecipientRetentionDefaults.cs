namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionDefaults(string Mode, string Version)
{
    public bool IsValid => AccountRecipientRetentionPolicy.IsGlobalMode(Mode);
    public string? Error => IsValid ? null : "La regla general de conservación de vínculos no es válida.";
}

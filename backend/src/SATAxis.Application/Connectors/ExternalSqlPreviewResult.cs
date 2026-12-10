using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Application.Connectors;

public sealed record ExternalSqlPreviewResult(
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    string DataSource,
    string Database,
    IReadOnlyList<string> Activity
)
{
    public IReadOnlyList<EnumeratedAccountIdentity>? AccountSample { get; init; }
    public int? UserCount => AccountSample?.Count(account => account.Kind == "Account");
    public int AccessCount => Rows.Count;

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> SampleRows =>
        (AccountSample ?? []).Select(account => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["tipo"] = account.Kind switch
            {
                "Group" => "Grupo SQL",
                "System" => "Cuenta del sistema SQL",
                _ => "Usuario SQL"
            },
            ["UserName"] = account.Name,
            ["ExternalAccountId"] = account.ExternalId
        }).Concat(Rows.Select(row => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(row)
        {
            ["tipo"] = "Acceso SQL"
        })).ToArray();
}

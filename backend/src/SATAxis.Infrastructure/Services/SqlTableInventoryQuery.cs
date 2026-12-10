using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

internal static class SqlTableInventoryQuery
{
    internal static string Build(IReadOnlyDictionary<string, string> config,
        ConnectorAccessMechanismConfiguration mechanism, int maximumRows, IReadOnlyList<string>? accounts)
    {
        static string Quote(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
                throw new InvalidOperationException("El identificador de tabla SQL no es válido.");
            return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
        }
        string Read(string key, string fallback = "") => config.GetValueOrDefault(key) ?? fallback;
        var native = Read("accountSource", "Native") == "Native";
        var name = native ? "name" : Quote(Read("accountNameColumn", "UserName"));
        var id = native
            ? "CONCAT(principal_id,N':',CONVERT(varchar(256),sid,1),N':',CONVERT(varchar(33),create_date,126))"
            : $"CONVERT(nvarchar(max),{Quote(Read("accountIdColumn", "Id"))})";
        var table = native ? "sys.database_principals" : $"{Quote(Read("accountTableSchema", "dbo"))}.{Quote(Read("accountTable"))}";
        var where = native ? "principal_id>4 AND type IN ('S','U','G','E','X')" : "1=1";
        if (accounts is not null) where += $" AND {id} IN ({string.Join(",", accounts)})";
        var accountKey = mechanism.AccountKey == "ExternalId" ? "a.ExternalAccountId" : "a.UserName";
        var application = string.IsNullOrEmpty(mechanism.ApplicationColumn) ? "N''" : $"r.{Quote(mechanism.ApplicationColumn)}";
        var status = string.IsNullOrEmpty(mechanism.StatusColumn) ? "" : $" AND r.{Quote(mechanism.StatusColumn)}=@SataxisActiveValue";
        return $$"""
            WITH Accounts AS (
                SELECT {{id}} AS ExternalAccountId, CONVERT(nvarchar(max),{{name}}) AS UserName
                FROM {{table}} WHERE {{where}}
            )
            SELECT TOP ({{Math.Clamp(maximumRows, 1, 50000)}}) a.UserName,a.ExternalAccountId,
                COALESCE({{application}},N'') AS ApplicationCode,CONVERT(nvarchar(max),r.{{Quote(mechanism.AccessColumn)}}) AS AccessCode
            FROM Accounts a JOIN {{Quote(mechanism.Schema)}}.{{Quote(mechanism.Table)}} r
                ON r.{{Quote(mechanism.AccountColumn)}}={{accountKey}}{{status}}
            ORDER BY a.UserName,ApplicationCode,AccessCode;
            """;
    }
}

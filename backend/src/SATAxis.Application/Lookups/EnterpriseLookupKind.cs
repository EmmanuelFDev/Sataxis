namespace SATAxis.Application.Lookups;

public static class EnterpriseLookupKind
{
    public static string Normalize(string kind)
    {
        var value = (kind ?? string.Empty).Trim().ToLowerInvariant().Replace('_', '-');
        return value switch
        {
            "company" or "empresa" or "empresas" => "companies",
            "person" or "people" or "personas" => "persons",
            "account" or "cuentas" => "accounts",
            "organizationunit" or "organizationunits" or "organization-unit" or "unidades" => "organization-units",
            "costcenter" or "costcenters" or "centro-costo" or "centros-costo" => "costcenters",
            "position" or "positions-laborales" => "positions",
            "laborrole" or "laborroles" or "rol-laboral" => "laborroles",
            "role" or "technical-roles" => "roles",
            "permission" or "technical-permissions" => "permissions",
            "technicalaccessresource" or "technical-access-resource" or "technical-access-resources" or "resources" => "technicalaccessresources",
            "technicalplatform" => "technicalplatforms",
            "application" or "apps" => "applications",
            "connector" => "connectors",
            "agiletribe" or "agile-tribe" or "tribe" => "agile-tribes",
            "agilesquad" or "agile-squad" or "squad" => "agile-squads",
            "agilechapter" or "agile-chapter" or "chapter" => "agile-chapters",
            "agileguild" or "agile-guild" or "guild" => "agile-guilds",
            "agilerole" or "agile-role" => "agile-roles",
            _ => value
        };
    }
}

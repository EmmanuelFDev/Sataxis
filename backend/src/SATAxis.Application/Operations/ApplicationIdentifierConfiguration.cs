namespace SATAxis.Application.Operations;

public sealed record ApplicationIdentifierConfiguration(string Column, string Type)
{
    public static ApplicationIdentifierConfiguration? FromMechanisms(IEnumerable<ConnectorAccessMechanismConfiguration> mechanisms)
    {
        var table = mechanisms.SingleOrDefault(x => x.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(x.ApplicationColumn));
        return table is null ? null : new(table.ApplicationColumn, table.ApplicationIdentifierType);
    }
}

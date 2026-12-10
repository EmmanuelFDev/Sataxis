using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConnectorConfigurationDefinition(
    [property: JsonRequired] ConnectorOperationDefinition[]? NativeOperations,
    [property: JsonRequired] string Mode,
    [property: JsonRequired] string ApplicationCode,
    [property: JsonRequired] string? BaseDn,
    [property: JsonRequired] string? UserFilter,
    [property: JsonRequired] string AccessQuery,
    [property: JsonRequired] string ScopedAccessQuery,
    [property: JsonRequired] IReadOnlyList<ConnectorAccessMechanismConfiguration> Mechanisms,
    [property: JsonRequired] string AccountSource,
    [property: JsonRequired] string ExternalAccountIdType,
    [property: JsonRequired] string AccountNamePolicyMode,
    [property: JsonRequired] string AccountNamePolicyExpression,
    [property: JsonRequired] bool AccountNamePolicyCaseSensitive,
    [property: JsonRequired] string AccountEnumerationQuery,
    [property: JsonRequired] string LookupByExternalIdCommandTemplate,
    [property: JsonRequired] string LookupByNameCommandTemplate,
    [property: JsonRequired] string AccountTableSchema,
    [property: JsonRequired] string AccountTable,
    [property: JsonRequired] string AccountIdColumn,
    [property: JsonRequired] string AccountNameColumn)
{
    public string RecipientRetentionMode { get; init; } = AccountRecipientRetentionPolicy.Inherit;
    public static ConnectorConfigurationDefinition From(PutConnectorConfigurationRequest value) => new(
        value.NativeOperations?.Select(ConnectorOperationDefinition.From).ToArray(),
        value.Mode,
        value.ApplicationCode,
        value.BaseDn,
        value.UserFilter,
        value.AccessQuery,
        value.ScopedAccessQuery,
        value.Mechanisms,
        value.AccountSource,
        value.ExternalAccountIdType,
        value.AccountNamePolicyMode,
        value.AccountNamePolicyExpression,
        value.AccountNamePolicyCaseSensitive,
        value.AccountEnumerationQuery,
        value.LookupByExternalIdCommandTemplate,
        value.LookupByNameCommandTemplate,
        value.AccountTableSchema,
        value.AccountTable,
        value.AccountIdColumn,
        value.AccountNameColumn) { RecipientRetentionMode = value.RecipientRetentionMode };

    public PutConnectorConfigurationRequest ToRequest() => new()
    {
        NativeOperations = NativeOperations?.Select(operation => operation.ToRequest()).ToArray(),
        Mode = Mode,
        ApplicationCode = ApplicationCode,
        BaseDn = BaseDn,
        UserFilter = UserFilter,
        AccessQuery = AccessQuery,
        ScopedAccessQuery = ScopedAccessQuery,
        Mechanisms = Mechanisms,
        AccountSource = AccountSource,
        ExternalAccountIdType = ExternalAccountIdType,
        AccountNamePolicyMode = AccountNamePolicyMode,
        RecipientRetentionMode = RecipientRetentionMode,
        AccountNamePolicyExpression = AccountNamePolicyExpression,
        AccountNamePolicyCaseSensitive = AccountNamePolicyCaseSensitive,
        AccountEnumerationQuery = AccountEnumerationQuery,
        LookupByExternalIdCommandTemplate = LookupByExternalIdCommandTemplate,
        LookupByNameCommandTemplate = LookupByNameCommandTemplate,
        AccountTableSchema = AccountTableSchema,
        AccountTable = AccountTable,
        AccountIdColumn = AccountIdColumn,
        AccountNameColumn = AccountNameColumn
    };
}

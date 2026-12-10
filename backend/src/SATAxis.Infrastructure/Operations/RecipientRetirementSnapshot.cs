using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record RecipientRetirementSnapshot(
    DateTimeOffset RequestedAt,
    long PersonId,
    long AccountId,
    long AccountTechnicalConnectionId,
    long BusinessApplicationConnectorId,
    long BusinessApplicationId,
    long ConnectorId,
    long TechnicalConnectionId,
    string AccountUsername,
    string AccountDomain,
    string ExternalAccountId,
    string ExternalAccountIdType,
    string ExternalScope,
    long[] RoleIds,
    long[] PermissionIds,
    long[] TaskIds,
    string ResolutionStatus = "",
    string ObservedAccountName = "")
{
    public const string Retiring = "Retiring";

    public static RecipientRetirementSnapshot? Read(string json)
    {
        try
        {
            var value = JsonSerializer.Deserialize<RecipientRetirementSnapshot>(json);
            return value is { PersonId: > 0, AccountId: > 0, AccountTechnicalConnectionId: > 0,
                BusinessApplicationConnectorId: > 0, BusinessApplicationId: > 0, ConnectorId: > 0, TechnicalConnectionId: > 0,
                AccountUsername: not null, AccountDomain: not null, ExternalAccountId: not null,
                ExternalAccountIdType: not null, ExternalScope: not null,
                RoleIds: not null, PermissionIds: not null, TaskIds: not null } ? value : null;
        }
        catch (JsonException) { return null; }
    }

    public bool Authorizes(ApplicationConnectorAccountRecipient recipient, Account account, AccessRemediationTask task)
        => !recipient.IsDeleted && recipient.Status == Retiring
           && recipient.PersonId == PersonId && account.PersonId == PersonId
           && recipient.AccountTechnicalConnectionId == AccountTechnicalConnectionId
           && recipient.BusinessApplicationConnectorId == BusinessApplicationConnectorId
           && recipient.AccountTechnicalConnection.TechnicalConnectionId == TechnicalConnectionId
           && string.Equals(account.Username, AccountUsername, StringComparison.OrdinalIgnoreCase)
           && string.Equals(account.Domain ?? "", AccountDomain, StringComparison.OrdinalIgnoreCase)
           && string.Equals(recipient.AccountTechnicalConnection.ResolutionStatus, ResolutionStatus, StringComparison.Ordinal)
           && ((ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                && !string.IsNullOrWhiteSpace(ExternalAccountId) && !string.IsNullOrWhiteSpace(ExternalAccountIdType)
                && string.Equals(recipient.AccountTechnicalConnection.ExternalAccountId, ExternalAccountId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(recipient.AccountTechnicalConnection.ExternalAccountIdType, ExternalAccountIdType, StringComparison.OrdinalIgnoreCase))
               || (ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                   && string.IsNullOrWhiteSpace(ExternalAccountId)
                   && string.IsNullOrWhiteSpace(recipient.AccountTechnicalConnection.ExternalAccountId)
                   && !string.IsNullOrWhiteSpace(ObservedAccountName)
                   && string.Equals(recipient.AccountTechnicalConnection.ObservedAccountName, ObservedAccountName, StringComparison.OrdinalIgnoreCase)))
           && string.Equals(recipient.AccountTechnicalConnection.ExternalScope ?? "", ExternalScope, StringComparison.OrdinalIgnoreCase)
           && account.Id == AccountId && task.PersonId == PersonId && task.AccountId == AccountId
           && task.ApplicationConnectorAccountRecipientId == recipient.Id
           && task.AccountTechnicalConnectionId == AccountTechnicalConnectionId
           && task.BusinessApplicationId == BusinessApplicationId && task.ConnectorId == ConnectorId
           && TaskIds.Contains(task.Id)
           && ((task.RemediationType == "GovernedRoleRevoke" && task.TechnicalRoleId.HasValue
                && RoleIds.Contains(task.TechnicalRoleId.Value) && !task.TechnicalPermissionId.HasValue)
               || (task.RemediationType == "GovernedPermissionRevoke" && task.TechnicalPermissionId.HasValue
                   && PermissionIds.Contains(task.TechnicalPermissionId.Value) && !task.TechnicalRoleId.HasValue));
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static partial class AccessRemediationObservationTarget
{
    private static readonly string[] ActiveStatuses = ["", "Active", "Activo", "Approved", "Aprobado"];
    internal static async Task<string> FingerprintAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken cancellationToken,
        bool requireFailed = true)
        => await FingerprintCoreAsync(db, task, await ReadTargetsAsync(db, [task], cancellationToken), cancellationToken, requireFailed);

    private static async Task<string> FingerprintCoreAsync(SataxisDbContext db, AccessRemediationTask task,
        ObservationTargets context, CancellationToken cancellationToken, bool requireFailed)
    {
        if (task.IsDeleted || task.Status != (requireFailed ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Running) || task.IsDryRunOnly
            || !task.AccountId.HasValue || !task.BusinessApplicationId.HasValue || !task.ConnectorId.HasValue
            || task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue)
            throw new InvalidOperationException("Sólo puede consultarse una operación fallida real que identifique una Cuenta, una Aplicación, un Conector y un único acceso técnico.");

        var recipient = context.Recipients.GetValueOrDefault(task.ApplicationConnectorAccountRecipientId ?? 0);
        if (task.ApplicationConnectorAccountRecipientId.HasValue && recipient is null)
            throw new InvalidOperationException("El destinatario original ya no est\u00e1 disponible para consultar esta operaci\u00f3n.");
        if (!task.ApplicationConnectorAccountRecipientId.HasValue
            && !await ObservedAccessRevocationAuthority.IsValidAsync(db, task, cancellationToken))
            throw new InvalidOperationException("El hallazgo observado o su identidad externa ya no autorizan consultar esta revocación.");
        var relation = context.Relations.GetValueOrDefault(recipient?.AccountTechnicalConnectionId ?? task.AccountTechnicalConnectionId ?? 0);
        var definition = recipient is null
            ? context.Definitions.SingleOrDefault(x => !x.IsDeleted && x.BusinessApplicationId == task.BusinessApplicationId && x.ConnectorId == task.ConnectorId)
            : context.Definitions.SingleOrDefault(x => x.Id == recipient.BusinessApplicationConnectorId);
        if (relation is null || definition is null
            || (recipient is not null && (recipient.PersonId != task.PersonId
                || !ActiveStatuses.Contains(recipient.Status)))
            || relation.IsDeleted || definition.IsDeleted || definition.Connector.IsDeleted
            || definition.Connector.TechnicalConnection.IsDeleted
            || !ActiveStatuses.Contains(definition.Connector.Status) || !ActiveStatuses.Contains(definition.Connector.TechnicalConnection.Status)
            || relation.AccountId != task.AccountId || definition.BusinessApplicationId != task.BusinessApplicationId
            || definition.ConnectorId != task.ConnectorId || relation.ConnectorId != definition.ConnectorId
            || relation.TechnicalConnectionId != definition.Connector.TechnicalConnectionId
            || (task.AccountTechnicalConnectionId.HasValue && relation.Id != task.AccountTechnicalConnectionId))
            throw new InvalidOperationException("La Cuenta, la Aplicación y el Conector actuales no coinciden con el objetivo de la operación fallida.");
        if (relation.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || string.IsNullOrWhiteSpace(relation.ExternalAccountId))
            throw new InvalidOperationException("La identidad externa debe estar verificada antes de consultar. Esta acción no crea ni vincula Cuentas.");

        var permission = context.Permissions.GetValueOrDefault(task.TechnicalPermissionId ?? 0);
        if (permission is not null && (permission.BusinessApplicationId != task.BusinessApplicationId
            || permission.ConnectorId != task.ConnectorId || !ActiveStatuses.Contains(permission.Status))) permission = null;
        var role = context.Roles.GetValueOrDefault(task.TechnicalRoleId ?? 0);
        if (role is not null && (role.BusinessApplicationId != task.BusinessApplicationId || role.ConnectorId != task.ConnectorId
            || role.MaterializationMode != TechnicalRoleMaterializationModes.PlatformEntitlement || !ActiveStatuses.Contains(role.Status))) role = null;
        var resourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        var resource = context.Resources.GetValueOrDefault(resourceId ?? 0);
        if (resource is not null && ((resource.BusinessApplicationId.HasValue && resource.BusinessApplicationId != task.BusinessApplicationId)
            || resource.TechnicalConnectionId != definition.Connector.TechnicalConnectionId)) resource = null;
        if (resource is null || string.IsNullOrWhiteSpace(resource.ExternalReference))
            throw new InvalidOperationException("El acceso original no tiene un recurso físico verificable en la Aplicación y Conexión Técnica actuales.");

        var account = context.Accounts.GetValueOrDefault(task.AccountId ?? 0);
        if (account is null || account.PersonId != task.PersonId)
            throw new InvalidOperationException("La Cuenta o su Identidad ya no coinciden con el objetivo de la operación.");
        var sap = definition.Connector.TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana;
        if (sap && (relation.ExternalAccountIdType != "SapClientUserName"
            || relation.ExternalAccountId.Length < 5 || relation.ExternalAccountId[3] != ':'
            || relation.ExternalAccountId[..3].Any(c => c < '0' || c > '9')
            || relation.ExternalAccountId[4..] != account.Username.Trim().ToUpperInvariant()))
            throw new InvalidOperationException("El origen SAP actual no coincide con la identidad registrada.");

        var material = JsonSerializer.Serialize(new
        {
            task.Id, task.PersonId, task.AccountId, task.BusinessApplicationId, task.ConnectorId,
            task.ApplicationConnectorAccountRecipientId, task.TechnicalRoleId, task.TechnicalPermissionId,
            AccountTechnicalConnectionId = relation.Id, relation.TechnicalConnectionId,
            relation.ExternalAccountId, relation.ExternalAccountIdType,
            IdentityProof = AccountIdentityContinuity.ObjectProofRevision(relation.ResolutionEvidenceJson, relation.ExternalAccountIdType),
            account.IdentityRevision, account.Username,
            ConnectionType = definition.Connector.TechnicalConnection.Type,
            Authority = sap ? AccessImpactService.CompletionAuthority(task) : "",
            ResourceId = resource.Id, ResourceReference = resource.ExternalReference,
            ResourceReferenceType = resource.ExternalReferenceType, ResourceScope = resource.ExternalScope,
            Action = permission?.Action ?? role?.Action, AccessRight = permission?.AccessRight ?? role?.AccessRight,
            AccessMechanismId = permission?.AccessMechanismId ?? role?.AccessMechanismId
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }
}

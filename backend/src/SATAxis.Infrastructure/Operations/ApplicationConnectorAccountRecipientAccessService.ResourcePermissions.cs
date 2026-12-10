using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<IReadOnlyList<string>?> RequireAccountOperationsAsync(IEnumerable<string> operations,
        bool changesRecipients, CancellationToken ct)
    {
        if (_permissions is null || _requester?.SysUserPublicId is null) return null;
        var keys = operations.Select(operation => ResourcePermissionCatalog.Key(nameof(Account), operation))
            .Concat([AccountPermissions.Read, AccountPermissions.ReadRecipients, PersonPermissions.Read]).ToHashSet(StringComparer.Ordinal);
        if (changesRecipients) keys.Add(AccountPermissions.ManageRecipients);
        await _permissions.RequireAsync(keys, ct);
        return keys.ToArray();
    }
}

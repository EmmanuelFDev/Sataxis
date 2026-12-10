using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task<UseCaseResponse> PatchAccountAsync(Guid personId, Guid accountId, JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        var ids = await ResolveAccountIdsAsync(personId, accountId, cancellationToken);
        return ids is null ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
            : await UpdateAccountCoreAsync(ids.Value.PersonId, ids.Value.AccountId, current =>
                PartialUpdateContract<PutAccountRequest>.Apply(current,
                    PartialUpdateContract<PutAccountRequest>.Read(payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json), cancellationToken);
    }

    public Task<UseCaseResponse> UpdateAccountByInternalIdsAsync(long internalPersonId, long internalAccountId,
        PutAccountRequest request, CancellationToken cancellationToken = default)
        => UpdateAccountCoreAsync(internalPersonId, internalAccountId, _ => request, cancellationToken);

    private async Task<UseCaseResponse> UpdateAccountCoreAsync(long personId, long accountId,
        Func<PutAccountRequest, PutAccountRequest> read, CancellationToken token)
    {
        var submissionKey = AccountModelSubmissionKey();
        var result = await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var account = await _db.Accounts.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == accountId && !x.IsDeleted && x.PersonId == personId, ct);
            if (account is null) return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            if (await ValidateAccountMutationAsync(account.Id, ct) is { } blocked) return blocked;
            if (!string.Equals(account.AccountType, "Named", StringComparison.OrdinalIgnoreCase))
                return UseCaseResponse.BadRequest("Desde la ficha de la Identidad sólo se pueden editar Cuentas personales.");

            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(account), ct);
            var before = AccountPut(account);
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, before.RowVersion);
            request.Username = request.Username.Trim();
            request.Domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim();
            request.Notes = string.IsNullOrWhiteSpace(request.Notes) ? string.Empty : request.Notes.Trim();
            var intent = PartialUpdateContract<PutAccountRequest>.Describe(before, request, ConsoleUpdateExecution.Json, request.RequestedProperties);
            return await SaveAccountModelCoreAsync(account, new SaveAccountModelRequest
            {
                RowVersion = request.RowVersion, Username = request.Username, Domain = request.Domain,
                IsPrivileged = request.IsPrivileged, Notes = request.Notes, Status = request.Status,
                OperationReason = request.OperationReason
            }, intent, ct, submissionKey: submissionKey);
        }, token);
        return await CompleteAccountModelSubmissionAsync(result, token);
    }

    private static PutAccountRequest AccountPut(Account account) => new()
    {
        RowVersion = account.RowVersion, Username = account.Username,
        Domain = string.IsNullOrWhiteSpace(account.Domain) ? null : account.Domain.Trim(),
        IsPrivileged = account.IsPrivileged, Notes = account.Notes ?? string.Empty,
        Status = account.Status
    };
}

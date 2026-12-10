using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed class AccountDiscoveryInputReader(SataxisDbContext db)
{
    public Task<IReadOnlyList<AccountDiscoveryPersonInput>> ReadAsync(AccountNamePolicy policy, CancellationToken cancellationToken)
        => ReadCoreAsync(policy, null, cancellationToken);

    internal Task<IReadOnlyList<AccountDiscoveryPersonInput>> ReadRetryBaselineAsync(AccountNamePolicy policy,
        IReadOnlyDictionary<Guid, InitialMainAccountResolution> resolutions, CancellationToken cancellationToken)
        => ReadCoreAsync(policy, resolutions, cancellationToken);

    private async Task<IReadOnlyList<AccountDiscoveryPersonInput>> ReadCoreAsync(AccountNamePolicy policy,
        IReadOnlyDictionary<Guid, InitialMainAccountResolution>? resolutions, CancellationToken cancellationToken)
    {
        var template = AccountNamePolicyTemplate.Parse(policy);
        var people = await db.Persons.AsNoTracking().OrderBy(x => x.Id).Select(x => new Person
        {
            Id = x.Id, PublicId = x.PublicId, EmployeeNumber = x.EmployeeNumber, FirstName = x.FirstName,
            LastName = x.LastName, Email = x.Email, AccountNameInputRevisionsJson = x.AccountNameInputRevisionsJson
        }).ToArrayAsync(cancellationToken);
        var mains = template.RequiredVariables.Contains("MainAccountName")
            ? await MainAccountService.ReadSourcesAsync(db, people, cancellationToken) : new Dictionary<Guid, MainAccountSource>();
        return people.Select(person =>
        {
            mains.TryGetValue(person.PublicId, out var main);
            var identityRevision = main?.IdentityRevision;
            if (main is { CanUse: true, AccountId: not null } && resolutions is not null
                && resolutions.TryGetValue(main.AccountId.Value, out var resolution)
                && resolution.PersonId == person.PublicId && resolution.Username == main.Username
                && resolution.IdentityRevision == main.IdentityRevision && main.PendingTaskIds.Count == 0)
                identityRevision = resolution.PreviousIdentityRevision;
            // Congelar también las entradas no evaluables. Una revisión vacía ocultaba
            // cambios reales mientras se conservaba el mismo código de conflicto.
            var revision = Hash(new { person = PersonRevision(person, template.RequiredVariables),
                main = main is null ? null : new { main.AccountId, IdentityRevision = identityRevision, main.Username,
                    pending = main.PendingTaskIds.Order().ToArray() } });
            if (main is not null && !main.CanUse)
                return new AccountDiscoveryPersonInput(person.PublicId, null, revision, main, main.Status, main.Error);
            try
            {
                var pattern = template.Bind(new Dictionary<string, string?>
                {
                    ["EmployeeNumber"] = person.EmployeeNumber, ["FirstName"] = person.FirstName,
                    ["LastName"] = person.LastName, ["Email"] = person.Email, ["MainAccountName"] = main?.Username
                });
                return new AccountDiscoveryPersonInput(person.PublicId, pattern, revision, main);
            }
            catch (AccountNamePolicyException error)
            { return new AccountDiscoveryPersonInput(person.PublicId, null, revision, main, "MissingPolicyInput", error.Message); }
        }).ToArray();
    }

    internal static string PersonRevision(Person person, IEnumerable<string> variables)
    {
        var epochs = JsonSerializer.Deserialize<Dictionary<string, Guid>>(person.AccountNameInputRevisionsJson) ?? [];
        var values = new Dictionary<string, string?> { ["EmployeeNumber"] = person.EmployeeNumber,
            ["FirstName"] = person.FirstName, ["LastName"] = person.LastName, ["Email"] = person.Email };
        return Hash(new { person.PublicId, variables = variables.Where(values.ContainsKey).Order()
            .Select(variable => new { variable, value = values[variable], epoch = epochs.GetValueOrDefault(variable) }) });
    }

    internal static IReadOnlyDictionary<Guid, string> ChangedInputs(IReadOnlyList<AccountDiscoveryPersonInput> frozen,
        IReadOnlyList<AccountDiscoveryPersonInput> current)
    {
        var before = frozen.ToDictionary(x => x.PersonId); var after = current.ToDictionary(x => x.PersonId);
        return before.Keys.Union(after.Keys).Where(id => !before.TryGetValue(id, out var old)
            || !after.TryGetValue(id, out var next) || old.Revision != next.Revision
            || (old.ErrorCode != next.ErrorCode && !IsVerifiedMainScopeRefresh(old, next)))
            .ToDictionary(id => id, _ => "Cambió una entrada de identificación o hay una solicitud relevante pendiente. No se reutilizó el valor anterior.");
    }

    private static bool IsVerifiedMainScopeRefresh(AccountDiscoveryPersonInput frozen, AccountDiscoveryPersonInput current) =>
        !string.IsNullOrWhiteSpace(frozen.Revision) && frozen.Pattern is null
        && frozen.ErrorCode == "MainAccountIdentityConflict" && current.ErrorCode is null && current.Pattern is not null
        && frozen.MainAccount is { Status: "MainAccountIdentityConflict", AccountId: not null, IdentityRevision: not null } before
        && current.MainAccount is { Status: "Available" } after
        && before.PersonId == frozen.PersonId && after.PersonId == current.PersonId
        && before.AccountId == after.AccountId && before.IdentityRevision == after.IdentityRevision && before.Username == after.Username
        && before.PendingTaskIds.Count == 0 && after.PendingTaskIds.Count == 0;

    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
}

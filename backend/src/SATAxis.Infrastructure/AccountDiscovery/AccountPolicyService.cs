using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed class AccountPolicyService(SataxisDbContext db, IMainAccountService mainAccounts,
    string? evaluatorEntryAssemblyPath = null) : IAccountPolicyService
{
    public Task<AccountPolicyView> ReadAsync(Guid? connectorId, CancellationToken cancellationToken = default)
        => ReadPolicyAsync(db, connectorId, cancellationToken);

    internal static async Task<AccountPolicyView> ReadPolicyAsync(
        SataxisDbContext db, Guid? connectorId, CancellationToken cancellationToken)
    {
        var mode = "Global";
        AccountNamePolicy? custom = null;
        string? connectorRevision = null;
        if (connectorId.HasValue)
        {
            var json = await db.Connectors.AsNoTracking().Where(x => x.PublicId == connectorId)
                .Select(x => x.OperationalConfigurationJson).SingleOrDefaultAsync(cancellationToken)
                ?? throw new AccountNamePolicyException("El Conector no existe o fue eliminado.");
            using var config = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            string Text(string key, string fallback = "") => config.RootElement.TryGetProperty(key, out var value)
                ? value.ToString() : fallback;
            mode = Text("accountNamePolicyMode", "Global");
            if (mode == "Custom")
                custom = new(Text("accountNamePolicyExpression"), ReadCaseSensitive(Text("accountNamePolicyCaseSensitive", "false")));
            connectorRevision = Text("accountNamePolicyRevision");
        }
        var keys = new[] { AccountNamePolicyResolver.GlobalExpressionKey, AccountNamePolicyResolver.GlobalCaseSensitiveKey };
        var rows = mode == "Global" ? await db.SystemParameters.IgnoreQueryFilters().AsNoTracking()
            .Where(x => keys.Contains(x.Key)).OrderBy(x => x.Id).ToListAsync(cancellationToken) : [];
        string Value(string key, string fallback) => rows.LastOrDefault(x => x.Key == key && !x.IsDeleted)?.Value ?? fallback;
        var expression = Value(keys[0], "");
        var global = string.IsNullOrWhiteSpace(expression) ? null : new AccountNamePolicy(expression, ReadCaseSensitive(Value(keys[1], "false")));
        var effective = AccountNamePolicyResolver.Resolve(new(mode, custom), global);
        // Las versiones de las filas propias detectan A→B→A sin invalidar por otras preferencias del sistema.
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            effective.Fingerprint, connectorRevision,
            globalRows = rows.Select(x => new { x.Id, x.Key, x.IsDeleted, x.RowVersion })
        }))));
        var message = effective.Source switch
        {
            "Disabled" => "No se infieren nombres: sólo se revisan las cuentas locales conocidas. No se demuestra ausencia de otras cuentas externas.",
            "GlobalAbsent" => "No hay política global definida: sólo se revisan las cuentas locales conocidas. No se demuestra ausencia de otras cuentas externas.",
            _ => "Se suman las coincidencias únicas de la política a las cuentas locales. Las coincidencias con varias Identidades quedan en ambigüedad."
        };
        return new(connectorId, mode, effective.Source, effective.Policy, revision,
            effective.Policy is null ? [] : AccountNamePolicyTemplate.Parse(effective.Policy).RequiredVariables.ToArray(), message);
    }

    private static bool ReadCaseSensitive(string value) => bool.TryParse(value, out var result) ? result
        : throw new AccountNamePolicyException("La opción de respetar mayúsculas de la política guardada no es válida.");

    public async Task<AccountPolicyPreview> PreviewAsync(AccountPolicyPreviewRequest request, CancellationToken cancellationToken = default)
    {
        var policy = new AccountNamePolicy(request.Expression, request.CaseSensitive);
        var now = DateTimeOffset.UtcNow;
        MainAccountSource? main = null;
        try
        {
            if (request.AccountNames is null || request.AccountNames.Count > 512
                || request.AccountNames.Any(x => x is null || x.Length > 4096))
                throw new AccountNamePolicyException("La prueba admite hasta 512 nombres de cuenta de hasta 4096 caracteres.");
            var template = AccountNamePolicyTemplate.Parse(policy);
            var person = await db.Persons.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == request.PersonId, cancellationToken)
                ?? throw new AccountNamePolicyException("La Identidad no existe o fue eliminada.");
            if (template.RequiredVariables.Contains("MainAccountName"))
            {
                main = await mainAccounts.ReadAsync(request.PersonId, cancellationToken);
                if (!main.CanUse) return new(request.PersonId, policy, null, main, [], main.Status, main.Error, now);
            }
            var pattern = template.Bind(new Dictionary<string, string?>
            {
                ["EmployeeNumber"] = person.EmployeeNumber, ["FirstName"] = person.FirstName,
                ["LastName"] = person.LastName, ["Email"] = person.Email, ["MainAccountName"] = main?.Username
            });
            await using var process = await AccountNamePolicyProcess.StartAsync(cancellationToken, evaluatorEntryAssemblyPath);
            var evaluation = (await process.EvaluateAsync(new([pattern], request.AccountNames), cancellationToken)).Single();
            var currentPerson = await db.Persons.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == request.PersonId, cancellationToken);
            if (currentPerson is null || AccountDiscoveryInputReader.PersonRevision(person, template.RequiredVariables)
                != AccountDiscoveryInputReader.PersonRevision(currentPerson, template.RequiredVariables))
                return new(request.PersonId, policy, null, main, [], "SourceChanged", "Los datos de identificación de la Identidad cambiaron. Repita la prueba.", now);
            if (main is not null)
            {
                var current = await mainAccounts.ReadAsync(request.PersonId, cancellationToken);
                if (!current.CanUse || current.AccountId != main.AccountId || current.IdentityRevision != main.IdentityRevision)
                    return new(request.PersonId, policy, null, current, [], "SourceChanged", "La cuenta principal cambió o tiene una propuesta pendiente. Repita la prueba.", now);
            }
            return new(request.PersonId, policy, pattern, main, evaluation.MatchingAccountIndices, evaluation.ErrorCode, evaluation.Error, now);
        }
        catch (AccountNamePolicyException error) { return new(request.PersonId, policy, null, main, [], "InvalidPolicy", error.Message, now); }
    }
}

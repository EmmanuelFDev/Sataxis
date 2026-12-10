using Microsoft.EntityFrameworkCore;
using SATAxis.Application.PersonFunctions;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class PersonFunctionPolicyService(SataxisDbContext db) : IPersonFunctionPolicyService
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Fields =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["AgileTribe"] = new Dictionary<string, string> { ["TribeOwner"] = "Responsable de Tribu" },
            ["AgileSquad"] = new Dictionary<string, string> { ["ProductOwner"] = "Responsable de Producto", ["TechnicalLead"] = "Líder Técnico", ["FunctionalOwner"] = "Responsable Funcional" },
            ["AgileChapter"] = new Dictionary<string, string> { ["ChapterLead"] = "Responsable de Chapter" },
            ["AgileGuild"] = new Dictionary<string, string> { ["CommunityLead"] = "Responsable de Guild" },
            ["OrganizationUnit"] = new Dictionary<string, string> { ["Responsible"] = "Responsable de Unidad Organizativa" },
            ["TechnicalPlatform"] = new Dictionary<string, string> { ["TechnicalOwner"] = "Responsable Técnico", ["FunctionalOwner"] = "Responsable Funcional", ["SecurityOwner"] = "Responsable de Seguridad" },
            ["BusinessApplication"] = new Dictionary<string, string> { ["TechnicalOwner"] = "Responsable Técnico", ["FunctionalOwner"] = "Responsable Funcional" }
        };

    public Task<bool> GetAllowMultipleAsync(CancellationToken cancellationToken = default) =>
        PersonFunctionPolicyPersistence.ReadAllowMultipleAsync(db, cancellationToken);

    public async Task<PersonFunctionPolicyPreview> PreviewExclusiveAsync(CancellationToken cancellationToken = default) =>
        await DescribeAsync(await PersonFunctionPolicyPersistence.FindConflictsAsync(db, null, false, cancellationToken), cancellationToken);

    public async Task<PersonFunctionPolicyPreview> PreviewDraftAsync(PersonFunctionDraftRequest request, CancellationToken cancellationToken = default)
    {
        if (!Fields.TryGetValue(request.EntityType, out var fields) || request.Functions is null
            || request.Functions.Keys.Any(key => !fields.ContainsKey(key)))
            throw new InvalidOperationException("El tipo de entidad o sus funciones de responsabilidad no son válidos.");
        if (request.ValidFrom.HasValue && request.ValidTo.HasValue && request.ValidFrom.Value >= request.ValidTo.Value)
            throw new InvalidOperationException("La fecha y hora hasta deben ser posteriores a la fecha y hora desde.");
        var id = request.EntityId.HasValue ? await ResolveAsync(request.EntityType, request.EntityId.Value, cancellationToken) : -1;
        var scope = new PersonFunctionScope(request.EntityType, id);
        var personPublicIds = request.Functions.Values.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var people = await db.Persons.AsNoTracking().Where(x => personPublicIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, cancellationToken);
        if (people.Count != personPublicIds.Length) throw new InvalidOperationException("Una Identidad del borrador ya no está disponible.");
        var functions = new List<PersonFunctionOccupancy>();
        if (request.Status is not ("Inactive" or "Inactivo" or "Inactiva" or "Removido" or "Removed"))
            foreach (var pair in request.Functions.Where(x => x.Value.HasValue))
                functions.Add(new(people[pair.Value!.Value], scope, "borrador", pair.Key, fields[pair.Key],
                    $"{scope.EntityType}:{scope.EntityId}:{pair.Key}", request.ValidFrom, request.ValidTo, "borrador"));
        var parentType = request.EntityType switch { "AgileSquad" => "AgileTribe", "OrganizationUnit" => "OrganizationUnit", _ => null };
        var parent = parentType is not null && request.ParentId.HasValue
            ? new PersonFunctionScope(parentType, await ResolveAsync(parentType, request.ParentId.Value, cancellationToken)) : null;
        var draft = new PersonFunctionDraft(scope, functions, parentType is not null, parent);
        // En un movimiento de jerarquía también se revisan funciones de descendientes.
        var conflicts = await PersonFunctionPolicyPersistence.FindConflictsAsync(db, null, null, cancellationToken, draft);
        return await DescribeAsync(conflicts, cancellationToken);
    }

    private Task<long> ResolveAsync(string type, Guid id, CancellationToken ct) => type switch
    {
        "AgileTribe" => ResolveAsync(db.AgileTribes, id, ct),
        "AgileSquad" => ResolveAsync(db.AgileSquads, id, ct),
        "AgileChapter" => ResolveAsync(db.AgileChapters, id, ct),
        "AgileGuild" => ResolveAsync(db.AgileGuilds, id, ct),
        "OrganizationUnit" => ResolveAsync(db.OrganizationUnits, id, ct),
        "TechnicalPlatform" => ResolveAsync(db.TechnicalPlatforms, id, ct),
        "BusinessApplication" => ResolveAsync(db.BusinessApplications, id, ct),
        _ => throw new InvalidOperationException("El tipo de entidad no admite esta consulta de funciones.")
    };

    private static async Task<long> ResolveAsync<T>(IQueryable<T> query, Guid id, CancellationToken ct) where T : PublicEntity =>
        await query.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct)
        ?? throw new InvalidOperationException("La entidad seleccionada ya no está disponible.");

    private async Task<PersonFunctionPolicyPreview> DescribeAsync(IReadOnlyList<PersonFunctionConflict> conflicts, CancellationToken ct)
    {
        var messages = new List<string>();
        foreach (var conflict in conflicts.Take(100))
            messages.Add(await PersonFunctionPolicyPersistence.DescribeAsync(db, conflict, ct));
        return new(conflicts.Count, messages.Distinct().ToArray());
    }
}

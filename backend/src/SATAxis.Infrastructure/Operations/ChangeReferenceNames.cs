using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Nombres de catálogo que formaban parte de la presentación al registrar un cambio.</summary>
internal sealed class ChangeReferenceNames
{
    internal static readonly ChangeReferenceNames Empty = new([]);

    private static readonly Dictionary<string, Type> FieldTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["personId"] = typeof(Person), ["responsiblePersonId"] = typeof(Person), ["functionalOwnerPersonId"] = typeof(Person),
        ["technicalOwnerPersonId"] = typeof(Person), ["ownerPersonId"] = typeof(Person),
        ["securityOwnerPersonId"] = typeof(Person), ["productOwnerPersonId"] = typeof(Person), ["technicalLeadPersonId"] = typeof(Person),
        ["functionalOwnerId"] = typeof(Person), ["companyId"] = typeof(Company), ["costCenterId"] = typeof(CostCenter),
        ["tribeOwnerPersonId"] = typeof(Person), ["chapterLeadPersonId"] = typeof(Person), ["communityLeadPersonId"] = typeof(Person),
        ["organizationUnitId"] = typeof(OrganizationUnit), ["parentId"] = typeof(OrganizationUnit),
        ["parentOrganizationUnitId"] = typeof(OrganizationUnit), ["sponsorOrganizationUnitId"] = typeof(OrganizationUnit),
        ["organizationUnitTypeId"] = typeof(OrganizationUnitType), ["organizationUnitPositionId"] = typeof(OrganizationUnitPosition),
        ["targetOrganizationUnitPositionId"] = typeof(OrganizationUnitPosition), ["positionId"] = typeof(Position),
        ["laborRoleId"] = typeof(LaborRole), ["agileRoleId"] = typeof(AgileRole), ["sysUserId"] = typeof(SysUser),
        ["sysRoleId"] = typeof(SysRole), ["sysGroupId"] = typeof(SysGroup), ["businessApplicationId"] = typeof(BusinessApplication),
        ["applicationId"] = typeof(BusinessApplication), ["tribeId"] = typeof(AgileTribe), ["squadId"] = typeof(AgileSquad),
        ["chapterId"] = typeof(AgileChapter), ["guildId"] = typeof(AgileGuild),
        ["technicalPlatformId"] = typeof(TechnicalPlatform), ["technicalConnectionId"] = typeof(TechnicalConnection),
        ["connectorId"] = typeof(Connector), ["accountId"] = typeof(Account), ["currentMainAccountId"] = typeof(Account),
        ["technicalRoleId"] = typeof(TechnicalRole), ["contributingTechnicalRoleId"] = typeof(TechnicalRole),
        ["firstTechnicalRoleId"] = typeof(TechnicalRole), ["secondTechnicalRoleId"] = typeof(TechnicalRole),
        ["technicalPermissionId"] = typeof(TechnicalPermission), ["firstTechnicalPermissionId"] = typeof(TechnicalPermission),
        ["secondTechnicalPermissionId"] = typeof(TechnicalPermission), ["technicalAccessResourceId"] = typeof(TechnicalAccessResource),
        ["businessProcessId"] = typeof(BusinessProcess), ["matrixGroupId"] = typeof(MatrixGroup),
        ["notificationRecipientUserId"] = typeof(SysUser)
    };
    private static readonly MethodInfo ReadCatalog = typeof(ChangeReferenceNames)
        .GetMethod(nameof(ReadCatalogAsync), BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly NameEntry[] _entries;
    private readonly Dictionary<(string Type, long Id), NameEntry> _byId = [];
    private readonly Dictionary<(string Type, Guid Id), NameEntry> _byPublicId = [];
    private readonly Dictionary<(string Type, Guid Id), string> _draftNames = [];

    private ChangeReferenceNames(NameEntry[] entries)
    {
        _entries = entries;
        foreach (var entry in entries)
        {
            _byId.Add((entry.EntityType, entry.InternalId), entry);
            _byPublicId.Add((entry.EntityType, entry.PublicId), entry);
        }
    }

    internal sealed record NameEntry(string EntityType, long InternalId, Guid PublicId, string Name, string Secondary)
    {
        internal string Display => EntityType == nameof(SysUser)
            ? ReportUserPresentation.Format(Name, Secondary)
            : string.IsNullOrEmpty(Secondary) || Secondary == Name ? Name : $"{Name} ({Secondary})";
    }

    internal readonly record struct Reference(Type Type, long? Id, Guid? PublicId)
    {
        internal static Reference For<T>(long? id) where T : PublicEntity => new(typeof(T), id, null);
    }

    internal readonly record struct DraftName(string EntityType, Guid Key, string Name);

    internal static ChangeReferenceNames Read(string json) => json == "{}" ? Empty
        : new(JsonSerializer.Deserialize<NameEntry[]>(json) ?? []);

    internal string Write() => _entries.Length == 0 ? "{}" : JsonSerializer.Serialize(_entries);

    internal NameEntry? Find(string entityType, long? id)
        => id is > 0 ? _byId.GetValueOrDefault((entityType, id.Value)) : null;

    internal NameEntry? FindByPublicId(string entityType, Guid? publicId)
        => publicId is { } id && id != Guid.Empty ? _byPublicId.GetValueOrDefault((entityType, id)) : null;

    internal NameEntry? Find<T>(long? id) where T : PublicEntity => Find(typeof(T).Name, id);

    internal string? Name(string field, JsonElement value) => FieldTypes.TryGetValue(field, out var type)
        ? Find(Identify(type, value))?.Name : null;

    internal JsonElement CanonicalReferences(JsonElement values)
        => JsonSerializer.SerializeToElement(CanonicalReferenceValue(values, null));

    private object? CanonicalReferenceValue(JsonElement value, Type? type) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(property => property.Name,
            property => CanonicalReferenceValue(property.Value, FieldTypes.GetValueOrDefault(
                property.Name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase) ? property.Name[..^1] : property.Name))),
        JsonValueKind.Array => value.EnumerateArray().Select(item => CanonicalReferenceValue(item, type)).ToArray(),
        _ => type is not null && Find(Identify(type, value)) is { } reference
            ? (object)reference.PublicId : value
    };

    internal string? Display(string field, JsonElement value)
    {
        if (!FieldTypes.TryGetValue(field, out var type)) return null;
        var reference = Identify(type, value);
        return Find(reference)?.Display
            ?? (reference.PublicId is Guid key ? _draftNames.GetValueOrDefault((type.Name, key)) : null);
    }

    private NameEntry? Find(Reference reference)
        => reference.Id is { } id ? Find(reference.Type.Name, id)
            : reference.PublicId is { } key ? _byPublicId.GetValueOrDefault((reference.Type.Name, key)) : null;

    internal bool Contains(Reference reference) => Find(reference) is not null;

    internal ChangeReferenceNames Select(IEnumerable<Reference> references, ChangeReferenceNames captured)
        => new(references.Select(reference => Find(reference) ?? captured.Find(reference)).OfType<NameEntry>()
            .DistinctBy(entry => (entry.EntityType, entry.InternalId)).ToArray());

    internal ChangeReferenceNames WithDraftNames(IEnumerable<DraftName> drafts)
    {
        var names = new ChangeReferenceNames(_entries);
        foreach (var draft in drafts)
            names._draftNames.TryAdd((draft.EntityType, draft.Key), draft.Name);
        return names;
    }

    internal static IEnumerable<Reference> ReferencesIn(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
                foreach (var reference in ReferencesIn(item)) yield return reference;
        }
        if (value.ValueKind != JsonValueKind.Object) yield break;
        foreach (var property in value.EnumerateObject())
        {
            var name = property.Name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase) ? property.Name[..^1] : property.Name;
            if (FieldTypes.TryGetValue(name, out var type))
            {
                if (property.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in property.Value.EnumerateArray())
                        yield return Identify(type, item);
                }
                else yield return Identify(type, property.Value);
            }
            foreach (var reference in ReferencesIn(property.Value)) yield return reference;
        }
    }

    private static Reference Identify(Type type, JsonElement value)
        => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) && id > 0 ? new(type, id, null)
            : value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var publicId) && publicId != Guid.Empty ? new(type, null, publicId)
            : new(type, null, null);

    internal async Task<ChangeReferenceNames> CaptureMissingAsync(IApplicationDataSession data, IEnumerable<Reference> references, CancellationToken ct)
    {
        var entries = new List<NameEntry>();
        foreach (var group in references.Where(x => (x.Id is > 0 || x.PublicId.HasValue) && Find(x) is null).Distinct().GroupBy(x => x.Type))
        {
            var ids = group.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
            var publicIds = group.Where(x => x.PublicId.HasValue).Select(x => x.PublicId!.Value).ToArray();
            if (group.Key == typeof(OrganizationUnitPosition))
            {
                entries.AddRange(await data.QueryAll<OrganizationUnitPosition>().AsNoTracking()
                    .Where(x => ids.Contains(x.Id) || publicIds.Contains(x.PublicId))
                    .Select(x => new NameEntry(nameof(OrganizationUnitPosition), x.Id, x.PublicId,
                        x.OrganizationUnit!.Name + " / " + x.Position!.Name, "")).ToArrayAsync(ct));
            }
            else if (group.Key == typeof(SysUser))
            {
                var users = await ReportUserPresentation.ReadAsync(data, ids.Select(x => (long?)x), publicIds, ct: ct);
                entries.AddRange(users.Select(x => new NameEntry(nameof(SysUser), x.InternalId, x.Id, x.Username, x.PersonName)));
            }
            else
            {
                var read = (Task<NameEntry[]>)ReadCatalog.MakeGenericMethod(group.Key).Invoke(null, [data, ids, publicIds, ct])!;
                entries.AddRange(await read);
            }
        }
        return new(_entries.Concat(entries).DistinctBy(entry => (entry.EntityType, entry.InternalId)).ToArray());
    }

    private static async Task<NameEntry[]> ReadCatalogAsync<T>(IApplicationDataSession data, long[] ids, Guid[] publicIds, CancellationToken ct)
        where T : PublicEntity
    {
        var entities = await data.QueryAll<T>().AsNoTracking().Where(x => ids.Contains(x.Id) || publicIds.Contains(x.PublicId)).ToArrayAsync(ct);
        return entities.Select(x => new NameEntry(typeof(T).Name, x.Id, x.PublicId,
            ExecutionQueueWaitingResourceReferenceResolver.DisplayName(x), ExecutionQueueWaitingResourceReferenceResolver.SecondaryText(x))).ToArray();
    }

    internal static Reference? Target(string entityType, long? id)
    {
        var type = FieldTypes.Values.FirstOrDefault(type => type.Name == entityType);
        return type is not null && id is > 0 ? new Reference(type, id, null) : null;
    }

    internal static Reference? TargetByPublicId(string entityType, Guid? publicId)
    {
        var type = FieldTypes.Values.FirstOrDefault(type => type.Name == entityType);
        return type is not null && publicId is { } id && id != Guid.Empty ? new Reference(type, null, id) : null;
    }

    internal static JsonElement Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : default;
        }
        catch (JsonException) { return default; }
    }
}

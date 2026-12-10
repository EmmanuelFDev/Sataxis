using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class ExecutionQueueWaitingResourceReferenceResolver
{
    private const string DirectResourceKind = "Direct";
    private const string AccountTechnicalConnectionResourceKind = "AccountTechnicalConnection";
    private const string CompositeResourceKind = "Composite";
    private static readonly MethodInfo LoadPublicEntitiesMethod = typeof(ExecutionQueueWaitingResourceReferenceResolver)
        .GetMethod(nameof(LoadPublicEntitiesAsync), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly Regex InternalEntityReferenceRegex = new(
        @"(?i)\b(Identidad|Cuenta-Conexi[oó]n T[eé]cnica|Conexi[oó]n T[eé]cnica|Cuenta|Conector|Recurso T[eé]cnico|Campa[nñ]a|Position|LaborRole|SysUser|TechnicalRole|TechnicalPermission|entidad(?:\s+[A-Za-z0-9_.-]+)?)\s*#\d+\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static async Task<IReadOnlyDictionary<long, ExecutionQueueResourceReferenceDto>> ResolveAsync(
        SataxisDbContext db,
        IReadOnlyList<ExecutionQueueItem> items,
        CancellationToken cancellationToken
    )
    {
        var waitingItems = items
            .Where(x => !string.IsNullOrWhiteSpace(x.WaitingForResource))
            .ToDictionary(x => x.Id);
        if (waitingItems.Count == 0)
        {
            return new Dictionary<long, ExecutionQueueResourceReferenceDto>();
        }

        var itemIds = waitingItems.Keys.ToArray();
        var resourceRows = await db.ExecutionQueueItemResources
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && itemIds.Contains(x.ExecutionQueueItemId))
            .Select(x => new { x.ExecutionQueueItemId, x.ResourceKey, x.SafeDescription })
            .ToListAsync(cancellationToken);
        var resources = resourceRows
            .Where(x => string.Equals(waitingItems[x.ExecutionQueueItemId].WaitingForResource,
                    x.SafeDescription, StringComparison.Ordinal)
                || IsOrderedEntityResource(waitingItems[x.ExecutionQueueItemId], x.ResourceKey))
            .Select(x => ParseResource(x.ExecutionQueueItemId, x.ResourceKey))
            .Where(x => x is not null)
            .Cast<WaitingResource>()
            .ToArray();
        if (resources.Length == 0)
        {
            return new Dictionary<long, ExecutionQueueResourceReferenceDto>();
        }

        var accountTechnicalConnectionIds = resources
            .Where(x => x.Kind == AccountTechnicalConnectionResourceKind)
            .Select(x => x.EntityId)
            .Distinct()
            .ToArray();
        var accountTechnicalConnections = accountTechnicalConnectionIds.Length == 0
            ? new Dictionary<long, AccountTechnicalConnectionReference>()
            : await db.AccountTechnicalConnections
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(x => accountTechnicalConnectionIds.Contains(x.Id))
                .Select(x => new AccountTechnicalConnectionReference(x.Id, x.AccountId, x.ConnectorId))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var requestedEntities = new List<RequestedEntity>();
        requestedEntities.AddRange(resources
            .Where(x => x.Kind is DirectResourceKind or CompositeResourceKind)
            .Select(x => new RequestedEntity(x.EntityType, x.EntityId)));
        requestedEntities.AddRange(resources
            .Where(x => x.Kind == CompositeResourceKind && x.RelatedEntityId.HasValue)
            .Select(x => new RequestedEntity(x.RelatedEntityType, x.RelatedEntityId!.Value)));
        foreach (var connection in accountTechnicalConnections.Values)
        {
            requestedEntities.Add(new RequestedEntity(nameof(Account), connection.AccountId));
            requestedEntities.Add(new RequestedEntity(nameof(Connector), connection.ConnectorId));
        }

        var publicEntities = await ResolvePublicEntitiesAsync(db, requestedEntities, cancellationToken);
        var result = new Dictionary<long, ExecutionQueueResourceReferenceDto>();
        foreach (var resource in resources)
        {
            ExecutionQueueResourceReferenceDto? reference = null;
            if (resource.Kind == DirectResourceKind)
            {
                reference = FindReference(publicEntities, resource.EntityType, resource.EntityId);
            }
            else if (resource.Kind == AccountTechnicalConnectionResourceKind
                     && accountTechnicalConnections.TryGetValue(resource.EntityId, out var connection))
            {
                reference = WithRelatedReference(
                    FindReference(publicEntities, nameof(Account), connection.AccountId),
                    "Conector",
                    FindReference(publicEntities, nameof(Connector), connection.ConnectorId));
            }
            else if (resource.Kind == CompositeResourceKind)
            {
                reference = WithRelatedReference(
                    FindReference(publicEntities, resource.EntityType, resource.EntityId),
                    EntityLabel(resource.RelatedEntityType),
                    resource.RelatedEntityId.HasValue
                        ? FindReference(publicEntities, resource.RelatedEntityType, resource.RelatedEntityId.Value)
                        : null);
            }

            if (reference is not null)
            {
                result.TryAdd(resource.ExecutionQueueItemId, reference);
            }
        }
        return result;
    }

    public static string PublicDescription(
        string value,
        ExecutionQueueResourceReferenceDto? reference
    )
    {
        if (reference is null)
        {
            return SanitizeUnresolvedReference(value);
        }

        return string.Join(" · ", new[]
        {
            $"{EntityLabel(reference.EntityType)}: {reference.DisplayName}",
            reference.SecondaryText
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static string PublicProgressMessage(
        string progressMessage,
        string waitingForResource,
        ExecutionQueueResourceReferenceDto? reference
    )
    {
        if (string.IsNullOrWhiteSpace(progressMessage))
        {
            return string.Empty;
        }

        var publicDescription = PublicDescription(waitingForResource, reference);
        var value = string.IsNullOrWhiteSpace(waitingForResource)
            ? progressMessage
            : progressMessage.Replace(waitingForResource, publicDescription, StringComparison.Ordinal);
        if (reference is not null)
            foreach (Match match in InternalEntityReferenceRegex.Matches(waitingForResource))
                value = value.Replace(match.Value, publicDescription, StringComparison.Ordinal);
        return SanitizeUnresolvedReference(value);
    }

    private static bool IsOrderedEntityResource(ExecutionQueueItem item, string resourceKey)
    {
        if (item.WaitingReasonCode is not (ExecutionQueueWaitingReasonCodes.PredecessorPending
            or ExecutionQueueWaitingReasonCodes.StateConflict) || !item.EntityId.HasValue)
            return false;
        var resource = ParseResource(item.Id, resourceKey);
        return resource?.Kind == DirectResourceKind && resourceKey.StartsWith("model-entity:", StringComparison.Ordinal)
            && resource.EntityId == item.EntityId.Value
            && NormalizeEntityType(resource.EntityType) == NormalizeEntityType(item.EntityType);
    }

    private static WaitingResource? ParseResource(
        long executionQueueItemId,
        string resourceKey
    )
    {
        var parts = resourceKey.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        return parts[0].ToLowerInvariant() switch
        {
            "person-access" when ParseId(parts, 1) is { } personId
                => Direct(executionQueueItemId, nameof(Person), personId),
            "model-entity" when parts.Length == 3 && ParseId(parts, 2) is { } modelEntityId
                => Direct(executionQueueItemId, parts[1], modelEntityId),
            "account" when ParseId(parts, 1) is { } accountId
                => Direct(executionQueueItemId, nameof(Account), accountId),
            "accounttechnicalconnection" when ParseId(parts, 1) is { } legacyConnectionId
                => AccountTechnicalConnection(executionQueueItemId, legacyConnectionId),
            "account-technical-connection" when parts.Length == 2 && ParseId(parts, 1) is { } connectionId
                => AccountTechnicalConnection(executionQueueItemId, connectionId),
            "account-technical-connection" when parts.Length == 3
                && ParseId(parts, 1) is { } compositeAccountId
                && ParseId(parts, 2) is { } accountConnectorId
                => Composite(executionQueueItemId, nameof(Account), compositeAccountId, nameof(Connector), accountConnectorId),
            "external-identity" when ParseId(parts, 1) is { } externalConnectionId
                => Direct(executionQueueItemId, nameof(TechnicalConnection), externalConnectionId),
            "technical-connection-resolution" when ParseId(parts, 1) is { } resolutionConnectionId
                => Direct(executionQueueItemId, nameof(TechnicalConnection), resolutionConnectionId),
            "connector-resolution" when ParseId(parts, 1) is { } resolutionConnectorId
                => Direct(executionQueueItemId, nameof(Connector), resolutionConnectorId),
            "certification-connector" when ParseId(parts, 1) is { } certificationConnectorId
                => Direct(executionQueueItemId, nameof(Connector), certificationConnectorId),
            "technical-resource" when parts.Length == 3
                && ParseId(parts, 1) is { } technicalResourceConnectorId
                && ParseId(parts, 2) is { } technicalResourceId
                => Composite(executionQueueItemId, nameof(TechnicalAccessResource), technicalResourceId, nameof(Connector), technicalResourceConnectorId),
            "certification-campaign" when ParseId(parts, 1) is { } campaignId
                => Direct(executionQueueItemId, nameof(CertificationCampaign), campaignId),
            _ => null
        };
    }

    private static WaitingResource Direct(long itemId, string entityType, long entityId)
        => new(itemId, DirectResourceKind, entityType, entityId, string.Empty, null);

    private static WaitingResource AccountTechnicalConnection(long itemId, long entityId)
        => new(itemId, AccountTechnicalConnectionResourceKind, string.Empty, entityId, string.Empty, null);

    private static WaitingResource Composite(
        long itemId,
        string entityType,
        long entityId,
        string relatedEntityType,
        long relatedEntityId
    ) => new(itemId, CompositeResourceKind, entityType, entityId, relatedEntityType, relatedEntityId);

    private static long? ParseId(string[] parts, int index)
    {
        return index < parts.Length
               && long.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
               && id > 0
            ? id
            : null;
    }

    private static async Task<Dictionary<EntityKey, ExecutionQueueResourceReferenceDto>> ResolvePublicEntitiesAsync(
        SataxisDbContext db,
        IReadOnlyList<RequestedEntity> requests,
        CancellationToken cancellationToken
    )
    {
        var result = new Dictionary<EntityKey, ExecutionQueueResourceReferenceDto>();
        var publicEntityTypes = db.Model.GetEntityTypes()
            .Select(x => x.ClrType)
            .Where(x => typeof(PublicEntity).IsAssignableFrom(x))
            .Distinct()
            .ToDictionary(x => NormalizeEntityType(x.Name), StringComparer.Ordinal);
        foreach (var group in requests
                     .Where(x => x.EntityId > 0 && !string.IsNullOrWhiteSpace(x.EntityType))
                     .GroupBy(x => NormalizeEntityType(x.EntityType), StringComparer.Ordinal))
        {
            if (!publicEntityTypes.TryGetValue(group.Key, out var entityType))
            {
                continue;
            }

            var ids = group.Select(x => x.EntityId).Distinct().ToArray();
            var method = LoadPublicEntitiesMethod.MakeGenericMethod(entityType);
            var task = (Task<Dictionary<long, ExecutionQueueResourceReferenceDto>>)method.Invoke(
                null,
                new object[] { db, ids, cancellationToken })!;
            var references = await task;
            foreach (var pair in references)
            {
                result[new EntityKey(group.Key, pair.Key)] = pair.Value;
            }
        }
        return result;
    }

    private static async Task<Dictionary<long, ExecutionQueueResourceReferenceDto>> LoadPublicEntitiesAsync<TEntity>(
        SataxisDbContext db,
        long[] ids,
        CancellationToken cancellationToken
    ) where TEntity : PublicEntity
    {
        var entities = await db.Set<TEntity>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
        return entities.ToDictionary(
            x => x.Id,
            x => new ExecutionQueueResourceReferenceDto(
                typeof(TEntity).Name,
                x.PublicId,
                DisplayName(x),
                SecondaryText(x)));
    }

    private static ExecutionQueueResourceReferenceDto? FindReference(
        IReadOnlyDictionary<EntityKey, ExecutionQueueResourceReferenceDto> references,
        string entityType,
        long entityId
    )
    {
        references.TryGetValue(new EntityKey(NormalizeEntityType(entityType), entityId), out var reference);
        return reference;
    }

    private static ExecutionQueueResourceReferenceDto? WithRelatedReference(
        ExecutionQueueResourceReferenceDto? primary,
        string relatedLabel,
        ExecutionQueueResourceReferenceDto? related
    )
    {
        if (primary is null || related is null)
        {
            return primary;
        }

        var relatedText = $"{relatedLabel}: {related.DisplayName} · ID público {related.EntityId:D}";
        return primary with
        {
            SecondaryText = string.Join(" · ", new[] { primary.SecondaryText, relatedText }
                .Where(x => !string.IsNullOrWhiteSpace(x)))
        };
    }

    internal static string DisplayName(PublicEntity entity)
    {
        if (entity is AccessDeviation deviation) return deviation.DeviationNumber;
        if (entity is Person person)
        {
            var fullName = string.Join(' ', new[] { person.FirstName, person.LastName }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            return string.IsNullOrWhiteSpace(fullName) ? "Identidad" : fullName;
        }

        var name = StringProperty(entity, "Name");
        var username = StringProperty(entity, "Username");
        var code = StringProperty(entity, "Code");
        var taskNumber = StringProperty(entity, "TaskNumber");
        return new[] { name, username, code, taskNumber }
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
            ?? EntityLabel(entity.GetType().Name);
    }

    internal static string SecondaryText(PublicEntity entity)
    {
        if (entity is Person person && !string.IsNullOrWhiteSpace(person.EmployeeNumber))
        {
            return $"Legajo {person.EmployeeNumber}";
        }

        var displayName = DisplayName(entity);
        var code = StringProperty(entity, "Code");
        var domain = StringProperty(entity, "Domain");
        return !string.IsNullOrWhiteSpace(code) && !code.Equals(displayName, StringComparison.OrdinalIgnoreCase)
            ? $"Código {code}"
            : string.IsNullOrWhiteSpace(domain) ? string.Empty : $"Dominio {domain}";
    }

    private static string? StringProperty(object value, string propertyName)
        => value.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)?.GetValue(value) as string;

    private static string NormalizeEntityType(string value)
        => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string EntityLabel(string entityType)
    {
        return NormalizeEntityType(entityType) switch
        {
            "person" => "Identidad",
            "account" => "Cuenta",
            "technicalconnection" => "Conexión técnica",
            "connector" => "Conector",
            "technicalaccessresource" => "Recurso técnico",
            "certificationcampaign" => "Campaña de certificación",
            "organizationunit" => "Unidad organizacional",
            "position" => "Posición",
            "laborrole" => "Rol laboral",
            "technicalrole" => "Rol técnico",
            "technicalpermission" => "Permiso técnico",
            "sysuser" => "Usuario del sistema",
            _ => string.IsNullOrWhiteSpace(entityType) ? "Entidad relacionada" : entityType
        };
    }

    private static string SanitizeUnresolvedReference(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var containedInternalReference = InternalEntityReferenceRegex.IsMatch(value);
        var sanitized = InternalEntityReferenceRegex.Replace(value, match =>
        {
            var label = match.Groups[1].Value;
            return label.StartsWith("entidad ", StringComparison.OrdinalIgnoreCase)
                ? EntityLabel(label[8..]) : EntityLabel(label);
        });
        return containedInternalReference && !sanitized.Contains("referencia pública no disponible", StringComparison.OrdinalIgnoreCase)
            ? $"{sanitized.Trim()} (referencia pública no disponible)"
            : sanitized;
    }

    private sealed record WaitingResource(
        long ExecutionQueueItemId,
        string Kind,
        string EntityType,
        long EntityId,
        string RelatedEntityType,
        long? RelatedEntityId
    );

    private sealed record RequestedEntity(string EntityType, long EntityId);

    private sealed record AccountTechnicalConnectionReference(long Id, long AccountId, long ConnectorId);

    private readonly record struct EntityKey(string EntityType, long EntityId);
}

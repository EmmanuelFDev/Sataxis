using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchScopeBuilder
{
    private readonly ICertificationScopeResolver _scopeResolver;
    private readonly CertificationWorkbenchLegacyScopeSelectionResolver _legacyScopeSelectionResolver;
    private readonly CertificationWorkbenchLegacyAccountScopeLoader _legacyAccountScopeLoader;
    private readonly CertificationWorkbenchLegacyScopePopulationLoader _legacyScopePopulationLoader;
    private readonly CertificationWorkbenchScopeEntityLoader _scopeEntityLoader;

    internal CertificationWorkbenchScopeBuilder(
        ICertificationScopeResolver scopeResolver,
        CertificationWorkbenchLegacyScopeSelectionResolver legacyScopeSelectionResolver,
        CertificationWorkbenchLegacyAccountScopeLoader legacyAccountScopeLoader,
        CertificationWorkbenchLegacyScopePopulationLoader legacyScopePopulationLoader,
        CertificationWorkbenchScopeEntityLoader scopeEntityLoader
    )
    {
        _scopeResolver = scopeResolver;
        _legacyScopeSelectionResolver = legacyScopeSelectionResolver;
        _legacyAccountScopeLoader = legacyAccountScopeLoader;
        _legacyScopePopulationLoader = legacyScopePopulationLoader;
        _scopeEntityLoader = scopeEntityLoader;
    }

    internal async Task<ScopeResult> BuildAsync(
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        if (payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty(
                "scopeDefinition",
                out var definitionElement
            )
            && definitionElement.ValueKind == JsonValueKind.Object)
        {
            var definition = CertificationScopeDefinitionParser.Parse(
                definitionElement.GetRawText()
            );
            var resolvedDefinition = await _scopeResolver.ResolveDefinitionAsync(
                definition,
                cancellationToken
            );
            return await BuildDefinitionAsync(
                resolvedDefinition,
                cancellationToken
            );
        }

        if (payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty(
                "dimensions",
                out var dimensionsElement
            )
            && dimensionsElement.ValueKind == JsonValueKind.Array)
        {
            var dimensions = JsonSerializer.Deserialize<List<CertificationScopeDimension>>(
                dimensionsElement.GetRawText(),
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }
            ) ?? [];
            return await BuildMultidimensionalAsync(
                dimensions,
                cancellationToken
            );
        }

        var legacySelection = ParseLegacyScopeSelection(payload);
        var resolvedLegacySelection = await _legacyScopeSelectionResolver.ResolveAsync(
            legacySelection,
            cancellationToken
        );
        var accounts = await _legacyAccountScopeLoader.LoadAsync(
            legacySelection,
            resolvedLegacySelection,
            cancellationToken
        );
        var population = await _legacyScopePopulationLoader.LoadAsync(
            resolvedLegacySelection,
            accounts,
            cancellationToken
        );
        var technicalScopeEntities = await _scopeEntityLoader.LoadLegacyTechnicalScopeAsync(
            new CertificationWorkbenchLegacyTechnicalScopeQuery(
                legacySelection.IsIdentityDerivedScope,
                legacySelection.IsPersonScope,
                resolvedLegacySelection.BusinessApplication,
                resolvedLegacySelection.TechnicalPlatform,
                resolvedLegacySelection.TechnicalRole,
                resolvedLegacySelection.TechnicalPermission,
                legacySelection.ConnectorPublicIds,
                population.AccountTechnicalPlatformIds,
                population.BusinessApplicationIds,
                population.RoleIds,
                population.PermissionIds
            ),
            cancellationToken
        );

        return CertificationWorkbenchScopeProjector.Project(
            new CertificationWorkbenchScopeProjectionSource
            {
                ScopeType = legacySelection.ScopeType,
                IsPersonScope = legacySelection.IsPersonScope,
                IncludeOrganizationDescendants = legacySelection.IncludeOrganizationDescendants,
                SelectedPersonCount = resolvedLegacySelection.Persons.Count,
                TribeCode = legacySelection.TribeCode,
                SquadCode = legacySelection.SquadCode,
                ChapterCode = legacySelection.ChapterCode,
                GuildCode = legacySelection.GuildCode,
                TechnicalPlatform = resolvedLegacySelection.TechnicalPlatform,
                BusinessApplication = resolvedLegacySelection.BusinessApplication,
                OrganizationUnit = resolvedLegacySelection.OrganizationUnit,
                Position = resolvedLegacySelection.Position,
                LaborRole = resolvedLegacySelection.LaborRole,
                PersonIds = population.PersonIds,
                Persons = population.Persons,
                Accounts = accounts,
                Connectors = technicalScopeEntities.Connectors,
                BusinessApplications = technicalScopeEntities.BusinessApplications,
                Roles = technicalScopeEntities.Roles,
                Permissions = technicalScopeEntities.Permissions
            }
        );
    }

    private static CertificationWorkbenchLegacyScopeSelection ParseLegacyScopeSelection(
        JsonElement payload
    )
    {
        var primaryScopeType = CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "primaryScopeType"
            )
            ?? CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "scopeType"
            )
            ?? "Person";
        var secondaryScopeType = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "secondaryScopeType"
        );
        var selectedScopeTypes = new[]
        {
            primaryScopeType,
            secondaryScopeType
        }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var technicalScopeType = selectedScopeTypes.FirstOrDefault(
            CertificationScopeTypeClassifier.IsTechnical
        );
        var organizationalScopeType = selectedScopeTypes.FirstOrDefault(x =>
            !CertificationScopeTypeClassifier.IsTechnical(x));
        var scopeType = organizationalScopeType
            ?? technicalScopeType
            ?? primaryScopeType;
        var isPersonScope = selectedScopeTypes.Any(
            CertificationScopeTypeClassifier.IsPerson
        );
        var isOrganizationalScope = selectedScopeTypes.Any(x =>
            !CertificationScopeTypeClassifier.IsTechnical(x));
        var isIdentityDerivedScope = isOrganizationalScope
            || selectedScopeTypes.Any(x =>
                x.Equals(
                    "Account",
                    StringComparison.OrdinalIgnoreCase
                ));

        return new CertificationWorkbenchLegacyScopeSelection(
            scopeType,
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "technicalPlatformId"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "businessApplicationId"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "organizationUnitId"
            ),
            CertificationWorkbenchPayloadReader.BoolProp(
                payload,
                "includeOrganizationDescendants",
                true
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "positionId"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "laborRoleId"
            ),
            CertificationWorkbenchPayloadReader.GuidArrayProp(
                payload,
                "personIds"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "accountId"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "technicalRoleId"
            ),
            CertificationWorkbenchPayloadReader.GuidProp(
                payload,
                "technicalPermissionId"
            ),
            CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "tribeCode"
            ) ?? string.Empty,
            CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "squadCode"
            ) ?? string.Empty,
            CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "chapterCode"
            ) ?? string.Empty,
            CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "guildCode"
            ) ?? string.Empty,
            CertificationWorkbenchPayloadReader.GuidArrayProp(
                payload,
                "connectorIds"
            ),
            isPersonScope,
            isIdentityDerivedScope
        );
    }

    private async Task<ScopeResult> BuildMultidimensionalAsync(
        IReadOnlyList<CertificationScopeDimension> dimensions,
        CancellationToken cancellationToken
    )
    {
        var resolved = await _scopeResolver.ResolveAsync(
            dimensions,
            cancellationToken
        );
        var entities = await _scopeEntityLoader.LoadMultidimensionalAsync(
            resolved,
            cancellationToken
        );

        return CertificationWorkbenchResolvedScopeProjector.ProjectMultidimensional(
            resolved,
            entities
        );
    }

    private async Task<ScopeResult> BuildDefinitionAsync(
        CertificationResolvedDefinitionScope resolved,
        CancellationToken cancellationToken
    )
    {
        var entities = await _scopeEntityLoader.LoadDefinitionAsync(
            resolved,
            cancellationToken
        );

        return CertificationWorkbenchResolvedScopeProjector.ProjectDefinition(
            resolved,
            entities
        );
    }
}

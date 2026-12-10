using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchEditableScopeDefinitionBuilder
{
    private readonly ICertificationScopeResolver _scopeResolver;

    public CertificationWorkbenchEditableScopeDefinitionBuilder(
        ICertificationScopeResolver scopeResolver
    )
    {
        _scopeResolver = scopeResolver;
    }

    public async Task<object?> BuildAsync(
        JsonElement storedPayload,
        CancellationToken cancellationToken
    )
    {
        if (!storedPayload.TryGetProperty("scopeDefinition", out var definitionElement)
            || definitionElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var definition = CertificationScopeDefinitionParser.Parse(definitionElement.GetRawText());
        var organizationalDimensions = new List<object>();
        foreach (
            var dimension in definition.OrganizationalSelection.Dimensions
                ?? Array.Empty<CertificationOrganizationalDimension>()
        )
        {
            organizationalDimensions.Add(new
            {
                type = dimension.Type,
                includedIds = dimension.IncludedIds ?? Array.Empty<Guid>(),
                excludedIds = dimension.ExcludedIds ?? Array.Empty<Guid>(),
                dimension.IncludeDescendants,
                includedItems = await _scopeResolver.GetOptionsByIdsAsync(
                    dimension.Type,
                    dimension.IncludedIds,
                    cancellationToken
                ),
                excludedItems = await _scopeResolver.GetOptionsByIdsAsync(
                    dimension.Type,
                    dimension.ExcludedIds,
                    cancellationToken
                )
            });
        }

        var technicalDimensions = new List<object>();
        foreach (
            var dimension in definition.TechnicalSelection.Dimensions
                ?? Array.Empty<CertificationTechnicalDimension>()
        )
        {
            technicalDimensions.Add(new
            {
                type = dimension.Type,
                includedIds = dimension.IncludedIds ?? Array.Empty<Guid>(),
                excludedIds = dimension.ExcludedIds ?? Array.Empty<Guid>(),
                includedItems = await _scopeResolver.GetOptionsByIdsAsync(
                    dimension.Type,
                    dimension.IncludedIds,
                    cancellationToken
                ),
                excludedItems = await _scopeResolver.GetOptionsByIdsAsync(
                    dimension.Type,
                    dimension.ExcludedIds,
                    cancellationToken
                )
            });
        }

        return new
        {
            definition.Orientation,
            organizationalSelection = new
            {
                definition.OrganizationalSelection.All,
                dimensions = organizationalDimensions
            },
            technicalSelection = new
            {
                definition.TechnicalSelection.All,
                dimensions = technicalDimensions
            }
        };
    }
}

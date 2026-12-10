using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.DynamicQueries;

internal sealed class DynamicResolvedPath
{
    public DynamicResolvedPath(
        IReadOnlyList<DynamicResolvedPathSegment> segments
    )
    {
        Segments = segments;
        CanonicalPath = string.Join('.', segments.Select(segment => segment.CanonicalName));
        EntitySegments = segments.SelectMany(segment => segment.EntitySegments).ToArray();
        FinalContractProperty = segments[^1].ContractProperty;
        FinalProperty = EntitySegments.LastOrDefault()?.Property;
        FinalNavigation = segments[^1].Navigation;
        TraversesCollection = EntitySegments.Any(segment => segment.IsCollection);
        FinalClrType = FinalContractProperty?.PropertyType ?? FinalProperty?.ClrType
            ?? throw new InvalidOperationException("La ruta dinámica no posee un tipo final.");
        IsNullable = FinalContractProperty is not null
            ? DynamicPropertyPathResolver.IsNullable(FinalContractProperty)
            : FinalProperty?.IsNullable == true;
    }

    public static DynamicResolvedPath Internal(
        IProperty property
    )
    {
        return new(new[]
        {
            new DynamicResolvedPathSegment(
                $"__internal_{property.Name}",
                null,
                new[] { DynamicEntityPathSegment.ForProperty(property) },
                null)
        });
    }

    public IReadOnlyList<DynamicResolvedPathSegment> Segments { get; }
    public IReadOnlyList<DynamicEntityPathSegment> EntitySegments { get; }
    public string CanonicalPath { get; }
    public PropertyInfo? FinalContractProperty { get; }
    public IProperty? FinalProperty { get; }
    public INavigationBase? FinalNavigation { get; }
    public Type FinalClrType { get; }
    public bool IsNullable { get; }
    public bool TraversesCollection { get; }
}

using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.DynamicQueries;

internal sealed record DynamicResolvedPathSegment(
    string CanonicalName,
    PropertyInfo? ContractProperty,
    IReadOnlyList<DynamicEntityPathSegment> EntitySegments,
    INavigationBase? Navigation
)
{
    public bool IsCollection => Navigation?.IsCollection == true;
}

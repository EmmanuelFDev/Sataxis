using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.DynamicQueries;

internal sealed record DynamicEntityPathSegment(
    IProperty? Property,
    INavigationBase? Navigation,
    bool PreserveDeletedContext = false
)
{
    public bool IsCollection => Navigation?.IsCollection == true;

    public static DynamicEntityPathSegment ForProperty(
        IProperty property
    )
    {
        return new(property, null);
    }
    public static DynamicEntityPathSegment ForNavigation(
        INavigationBase navigation,
        bool preserveDeletedContext = false
    )
    {
        return new(null, navigation, preserveDeletedContext);
    }
}

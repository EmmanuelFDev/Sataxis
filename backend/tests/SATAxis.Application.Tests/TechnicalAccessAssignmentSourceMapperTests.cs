using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalAccessAssignmentSourceMapperTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void ASharedAssignmentKeepsTheLastEffectiveOriginRegardlessOfEnumeration(bool reverse, bool permanent)
    {
        var firstEnd = DateTimeOffset.Parse("2026-11-01T10:00:00Z");
        DateTimeOffset? lastEnd = permanent ? null : firstEnd.AddDays(1);
        EffectiveAccessOrigin[] origins =
        [
            new("FormalContextualRole", 10, "Rol temporal", "Primer origen", PersonOrganizationalAssignmentId: 7, ValidTo: firstEnd),
            new("FormalContextualRole", 11, "Otro Rol vigente", "Segundo origen", PersonOrganizationalAssignmentId: 7, ValidTo: lastEnd),
            new("FormalContextualRole", 12, "Otra asignación", "Origen separado", PersonOrganizationalAssignmentId: 8, ValidTo: firstEnd)
        ];
        var sources = TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(reverse ? origins.Reverse() : origins);
        Assert.Equal(2, sources.Count);
        Assert.Equal(lastEnd, sources.Single(x => x.SourceReference == "7").ValidUntil);
        Assert.Equal(firstEnd, sources.Single(x => x.SourceReference == "8").ValidUntil);
    }
}

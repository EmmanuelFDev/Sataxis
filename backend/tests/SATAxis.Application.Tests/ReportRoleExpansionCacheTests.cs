using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ReportRoleExpansionCacheTests
{
    [Fact]
    public void CapacityEvictsWholeRootsAndPreservesEmptyResolutionAndTargetKind()
    {
        var cache = new ReportRoleExpansionCache(640);
        cache.Add(1, [(true, 7), (false, 7)]);
        cache.Add(2, []);
        Assert.Equal(new[] { (true, 7L), (false, 7L) }, cache.Find(1));
        Assert.Empty(cache.Find(2)!);
        Assert.Null(cache.Find(3));
        Assert.Equal(576, cache.ChargedBytes);

        cache.Add(3, [(false, 8)]);
        Assert.Null(cache.Find(1));
        Assert.Empty(cache.Find(2)!);
        Assert.Equal(new[] { (false, 8L) }, cache.Find(3));
        Assert.InRange(cache.ChargedBytes, 0, 640);

        // Una raíz mayor que la caché sigue resolviéndose por su ventana. No
        // retira entradas útiles ni puede hacer crecer la memoria retenida.
        cache.Add(4, Enumerable.Range(1, 20).Select(id => (false, (long)id)).ToArray());
        Assert.Null(cache.Find(4));
        Assert.NotNull(cache.Find(3));
        Assert.InRange(cache.ChargedBytes, 0, 640);
        Assert.Null(new ReportRoleExpansionCache().Find(3));
    }
}

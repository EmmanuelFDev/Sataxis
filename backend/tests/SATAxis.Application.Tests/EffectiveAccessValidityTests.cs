using SATAxis.Application.TechnicalAccess;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessValidityTests
{
    [Fact]
    public void LatestFiniteOriginDefinesExpiration()
    {
        var firstExpiration = new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero);
        var lastExpiration = new DateTimeOffset(2026, 9, 15, 0, 0, 0, TimeSpan.Zero);
        var access = CreateAccess(
            new EffectiveAccessOrigin("Role", 1, "Primero", "Primera fuente", ValidTo: firstExpiration),
            new EffectiveAccessOrigin("Role", 2, "Último", "Última fuente", ValidTo: lastExpiration));

        var resolved = access.TryResolveExpectedExpiresAt(7, out var expiresAt);

        Assert.True(resolved);
        Assert.Equal(lastExpiration, expiresAt);
    }

    [Fact]
    public void OriginWithoutExpirationKeepsPermissionIndefinite()
    {
        var access = CreateAccess(
            new EffectiveAccessOrigin("Role", 1, "Temporal", "Fuente temporal", ValidTo: DateTimeOffset.UtcNow.AddDays(5)),
            new EffectiveAccessOrigin("Role", 2, "Permanente", "Fuente sin vencimiento"));

        var resolved = access.TryResolveExpectedExpiresAt(7, out var expiresAt);

        Assert.True(resolved);
        Assert.Null(expiresAt);
    }

    [Fact]
    public void AccountSpecificOriginsFromAnotherAccountAreIgnored()
    {
        var ownExpiration = new DateTimeOffset(2026, 8, 25, 0, 0, 0, TimeSpan.Zero);
        var access = CreateAccess(
            new EffectiveAccessOrigin("DirectAssignment", 1, "Cuenta propia", "Fuente propia", AccountId: 7, ValidTo: ownExpiration),
            new EffectiveAccessOrigin("DirectAssignment", 2, "Otra cuenta", "Fuente ajena", AccountId: 8));

        var resolved = access.TryResolveExpectedExpiresAt(7, out var expiresAt);

        Assert.True(resolved);
        Assert.Equal(ownExpiration, expiresAt);
    }

    [Fact]
    public void NoApplicableOriginDoesNotResolveExpiration()
    {
        var access = CreateAccess(
            new EffectiveAccessOrigin("DirectAssignment", 1, "Otra cuenta", "Fuente ajena", AccountId: 8));

        var resolved = access.TryResolveExpectedExpiresAt(7, out var expiresAt);

        Assert.False(resolved);
        Assert.Null(expiresAt);
    }

    private static EffectiveTechnicalAccess CreateAccess(params EffectiveAccessOrigin[] origins)
    {
        return new(
            "Permission",
            10,
            Guid.NewGuid(),
            "PERM-10",
            "Permiso 10",
            3,
            "Plataforma",
            4,
            "Aplicación",
            true,
            true,
            EffectiveAccessClassifications.Ok,
            origins,
            []);
    }
}

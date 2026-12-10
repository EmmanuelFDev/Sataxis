using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

internal static class AssignedCompositionEvent194Sql
{
    internal sealed record Definition(AssignedCatalogEvent194Sql.AccessGraph Access, TechnicalPermission Added,
        TechnicalRole BeforeRole, TechnicalRole AfterRole, Guid[] BeforeRoles, Guid[] BeforePermissions, Guid[] AfterRoles, Guid[] AfterPermissions);

    internal static async Task<Definition> SeedAsync(SataxisDbContext db, Person focus, Person other, string variant)
    {
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(db, focus, other);
        var connector = await db.Connectors.SingleAsync(x => x.Id == access.Shared.ConnectorId);
        var resource = new TechnicalAccessResource { Code = "NUEVO194", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "NUEVO194", ExternalReferenceType = "SamAccountName", BusinessApplicationId = access.Shared.BusinessApplicationId,
            TechnicalConnectionId = connector.TechnicalConnectionId };
        db.Add(resource); await db.SaveChangesAsync();
        var added = new TechnicalPermission { Code = "NUEVO194", Name = "Destino incorporado por composición",
            BusinessApplicationId = access.Shared.BusinessApplicationId, ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        var beforeRole = new TechnicalRole { Code = "ANTERIOR194", Name = "Contenedor anterior" };
        var afterRole = new TechnicalRole { Code = "POSTERIOR194", Name = "Contenedor nuevo" };
        db.AddRange(added, beforeRole, afterRole); await db.SaveChangesAsync();
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = added.Id, OperationType = operation, ExecutionMode = "InheritConnector" });
        db.AddRange(new TechnicalRolePermission { TechnicalRoleId = beforeRole.Id, TechnicalPermissionId = access.Shared.Id },
            new TechnicalRolePermission { TechnicalRoleId = afterRole.Id, TechnicalPermissionId = added.Id });
        await db.SaveChangesAsync();
        var roleChange = variant == "ReplaceRole";
        return new(access, added, beforeRole, afterRole,
            roleChange ? [beforeRole.PublicId] : [],
            variant == "AddPermission" || roleChange ? [] : [access.Shared.PublicId],
            roleChange ? [afterRole.PublicId] : [],
            variant switch { "RemovePermission" or "ReplaceRole" => [], "ReplacePermission" => [added.PublicId], _ => [access.Shared.PublicId] });
    }

    internal static async Task VerifyAddedAsync(SataxisDbContext db, Person focus, Definition definition, string variant)
    {
        var expected = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(variant is "ReplacePermission" or "ReplaceRole", expected!.Permissions.Any(x => x.AccessId == definition.Added.Id && x.Expected));
        Assert.Contains(expected.Permissions, x => x.AccessId == definition.Access.Shared.Id && x.Expected);
    }
}

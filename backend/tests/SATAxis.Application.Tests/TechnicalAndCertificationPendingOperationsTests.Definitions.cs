using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations.ModelDefinitions;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalAndCertificationPendingOperationsTests
{
    [Theory, InlineData(true), InlineData(false)]
    public async Task ApplicationResourceContextUsesTheFrozenDefinitionIdWithoutDraftVersions(bool roleChange)
    {
        await using var db = Database(); var data = await Seed(db, "STATE-ID");
        var original = await db.TechnicalAccessResources.SingleAsync();
        var next = new TechnicalAccessResource { Code = "NEXT", TechnicalConnectionId = data.Connection.Id,
            BusinessApplicationId = data.Application.Id, ExternalReference = "next", ExternalReferenceType = "Text" };
        var unrelated = new TechnicalAccessResource { Code = "OTHER", TechnicalConnectionId = data.Connection.Id,
            BusinessApplicationId = data.Application.Id, ExternalReference = "other", ExternalReferenceType = "Text" };
        db.AddRange(next, unrelated); await db.SaveChangesAsync();
        var application = new SaveBusinessApplicationRequest(data.Application.Code, data.Application.Name, "", "Medium",
            null, null, "Active", "Annual", [], [data.Connector.PublicId]);
        var role = new SaveTechnicalRoleModelRequest(data.Role.Code, data.Role.Name, data.Application.PublicId,
            data.Connector.PublicId, "", "Medium", "Active", [], TechnicalAccessResourceId: original.PublicId);
        var permission = new SaveTechnicalPermissionModelRequest(data.Permission.Code, data.Permission.Name,
            data.Application.PublicId, data.Connector.PublicId, original.PublicId, null, "Read", "", "Medium", "Active");
        var id = roleChange ? data.Role.PublicId : data.Permission.PublicId;
        object current = roleChange ? TechnicalRoleDefinition.From(role) : TechnicalPermissionDefinition.From(permission);
        var baseline = new object[] {
            new { Id = Guid.NewGuid(), RowVersion = "AAAAAAAAAAE=", Definition = new { TechnicalAccessResourceId = unrelated.PublicId } },
            new { Id = id, RowVersion = "AAAAAAAAAAE=", Definition = current }
        };
        var proposed = BusinessApplicationDefinition.From(new(application, null,
            roleChange ? [] : [new(Guid.NewGuid(), id, "Update", permission with { TechnicalAccessResourceId = next.PublicId }, null)],
            roleChange ? [new(Guid.NewGuid(), id, "Update", role with { TechnicalAccessResourceId = next.PublicId }, null)] : [], null));
        var task = await Proposal(db, data.Application, new { }, new {
            Baseline = new { Profile = BusinessApplicationProfileDefinition.From(application),
                Connectors = new[] { new { ConnectorId = data.Connector.PublicId } },
                Roles = roleChange ? baseline : [], Permissions = roleChange ? [] : baseline },
            Definition = proposed
        });
        foreach (var resource in new[] { original, next })
            Assert.Contains(Assert.Single(await States(db, resource)).PendingOperations, value => value.TaskId == task.PublicId);
        Assert.Empty(await States(db, unrelated));
    }
}

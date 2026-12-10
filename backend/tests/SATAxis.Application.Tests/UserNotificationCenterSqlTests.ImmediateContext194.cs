using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task ImmediateCatalogContext194FreezesPublicChangesAndActorWithoutInventingATask(bool brief)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var user = (await UsersAsync(setup))[0];
        var person = new Person { EmployeeNumber = "ACTOR194", FirstName = "Ana", LastName = "Histórica" };
        setup.Add(person); await setup.SaveChangesAsync(); user.PersonId = person.Id; await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(user));
        PublicEntity resource = brief ? new CostCenter { Code = "CONTEXT194", Name = "Nombre anterior" }
            : new TechnicalPlatform { Code = "CONTEXT194", Name = "Nombre anterior" };
        db.Add(resource); await db.SaveChangesAsync();
        var before = NotificationCatalogContext.Values(db, resource);
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(before.GetRawText())!;
        values["password"] = JsonSerializer.SerializeToElement("secreto194");
        values["operationReason"] = JsonSerializer.SerializeToElement("Motivo privado194");
        values["flows"] = JsonSerializer.SerializeToElement(new[] { new { PrivateDefinition = "definición privada194" } });
        db.Entry(resource).Property("Name").CurrentValue = "Nombre aplicado"; await db.SaveChangesAsync();
        if (brief) await CatalogModelNotice.PublishAppliedAsync(db, resource, [ExecutionOperationTypes.UpdateAttributes], default, beforeValues: values);
        else await FormalCatalogNotice.CaptureAsync(db, resource, [ExecutionOperationTypes.UpdateAttributes], [], default, beforeValues: values);
        var occurrence = await db.NotificationOccurrences.SingleAsync(); var copy = await db.UserNotifications.SingleAsync();
        Assert.Null(occurrence.ExecutionId); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.DoesNotContain("privad", occurrence.ContextJson!); Assert.DoesNotContain("secreto194", occurrence.ContextJson!);
        Assert.DoesNotContain("password", occurrence.ContextJson!); Assert.DoesNotContain("flows", occurrence.ContextJson!);
        copy.IsRead = true; copy.IsArchived = true; await db.SaveChangesAsync(); var version = copy.RowVersion.ToArray();
        var saved = occurrence.ContextJson;
        var currentUser = await db.SysUsers.SingleAsync(x => x.Id == user.Id); currentUser.Username = "ana-renombrada";
        var currentPerson = await db.Persons.SingleAsync(x => x.Id == person.Id); currentPerson.FirstName = "Nombre posterior";
        db.Entry(resource).Property("Name").CurrentValue = "Nombre posterior";
        db.Remove(resource); await db.SaveChangesAsync();
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        foreach (var actor in new[] { new Actor(user), new Actor(user, []) })
        {
            if (actor.Roles.Count == 0)
            {
                db.RemoveRange(await db.SysUserRoles.Where(value => value.SysUserId == user.Id).ToArrayAsync());
                await db.SaveChangesAsync();
                Assert.Empty(await new NotificationAccessPolicy(db).RolesAsync(user.Id, default));
            }
            var detail = (await new UserNotificationCenterService(db, actor).DetailAsync(copy.PublicId, default))!;
            var context = Assert.IsType<SATAxis.Application.Notifications.NotificationContextDto>(detail.Context);
            Assert.True(context.IsPublicEventSnapshot); Assert.Empty(context.ResourceType);
            var change = Assert.Single(context.Changes, x => x.Field == "Nombre");
            Assert.Equal("Nombre anterior", change.Before); Assert.Equal("Nombre aplicado", change.After);
            Assert.Equal("ana", context.TaskActors!.Requester!.Username); Assert.Equal("Ana Histórica", context.TaskActors.Requester.PersonName);
            Assert.Empty(context.RequestReason); Assert.Empty(context.Observations); Assert.False(detail.CanOpenOrigin);
            Assert.True(detail.Notification.IsRead); Assert.True(detail.Notification.IsArchived);
        }
        await db.Entry(copy).ReloadAsync(); await db.Entry(occurrence).ReloadAsync();
        Assert.Equal(version, copy.RowVersion); Assert.Equal(saved, occurrence.ContextJson);
        Assert.Single(await db.NotificationOccurrences.ToArrayAsync()); Assert.Single(await db.UserNotifications.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateCatalogContext194RollsBackWithTheFactAndLeavesLegacyNoticesWithoutInventedHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var user = (await UsersAsync(setup))[0];
        await using var db = new SataxisDbContext(fixture.Options, new Actor(user));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var resource = new CostCenter { Code = "ROLL194", Name = "Cambio no confirmado" }; db.Add(resource); await db.SaveChangesAsync(ct);
            await CatalogModelNotice.PublishAppliedAsync(db, resource, [ExecutionOperationTypes.Create], ct);
            throw new InvalidOperationException("Fallo posterior al aviso");
        }, retryOperation: false));
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await verify.UserNotifications.ToArrayAsync());
        Assert.False(await verify.CostCenters.AnyAsync(x => x.Code == "ROLL194"));
        var id = Guid.NewGuid();
        var legacy = new NotificationOccurrence { SourceType = "Catalog", SourceId = id, ResourceId = Guid.NewGuid(),
            ResourceType = nameof(CostCenter), EventKey = $"catalog:{id:D}:applied", Kind = "ProcessResult",
            Title = "Hecho anterior", Summary = "Sin fotografía propia", PermissionModule = "access-change-tasks" };
        await new NotificationPublisher(verify).PublishAsync(legacy, [user.Id], "Solicitante", default); await verify.SaveChangesAsync();
        var copy = await verify.UserNotifications.SingleAsync(); var detail = (await Center(verify, user).DetailAsync(copy.PublicId, default))!;
        Assert.Null(detail.Context); Assert.Null(legacy.ContextJson);
        Assert.False(verify.Database.HasPendingModelChanges());
    }
}

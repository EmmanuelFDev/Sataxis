using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task LongReceiptReason194DoesNotBlockTheResultOrRewriteFrozenEvidence(bool mapped)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var longReason = new string('x', 254) + "😀" + new string('é', 500);
        var frozen = JsonSerializer.Serialize(new { contextualRecipients = new Dictionary<long, string> { [user.Id] = longReason } });
        var id = Guid.NewGuid();
        var fact = new NotificationOccurrence
        {
            SourceType = "Catalog", SourceId = id, ResourceId = Guid.NewGuid(), ResourceType = nameof(LaborRole),
            EventKey = $"catalog:{id:D}:result:Completed:1", Kind = "ProcessResult", Severity = "Success",
            Title = "Resultado conservado", Summary = "Resultado original", PermissionModule = "access-change-tasks",
            ContextJson = frozen
        };
        var reasons = mapped ? new Dictionary<long, string> { [user.Id] = longReason } : null;
        await new NotificationPublisher(db).PublishAsync(fact, [user.Id, user.Id], longReason, default, reasons);
        await db.SaveChangesAsync();
        var copy = await db.UserNotifications.SingleAsync();
        Assert.Equal(256, db.Model.FindEntityType(typeof(UserNotification))!.FindProperty(nameof(UserNotification.ReceiptReason))!.GetMaxLength());
        Assert.Equal(new string('x', 254) + "…", copy.ReceiptReason);
        Assert.DoesNotContain("�", copy.ReceiptReason);
        Assert.Equal(frozen, (await db.NotificationOccurrences.SingleAsync()).ContextJson);
        if (mapped) Assert.Equal(longReason, reasons![user.Id]);
        copy.IsRead = true; copy.IsArchived = true;
        await db.SaveChangesAsync();
        var version = copy.RowVersion.ToArray();
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = fact.EventKey, Kind = fact.Kind, Title = "No debe sustituir el hecho original"
        }, [user.Id], "Motivo posterior", default);
        await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        var stored = await verify.UserNotifications.SingleAsync();
        Assert.True(stored.IsRead); Assert.True(stored.IsArchived); Assert.Equal(version, stored.RowVersion);
        var original = await verify.NotificationOccurrences.SingleAsync();
        Assert.Equal("Resultado conservado", original.Title); Assert.Equal(frozen, original.ContextJson);
        Assert.Single(await verify.UserNotifications.ToArrayAsync());
    }
}

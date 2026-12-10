using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class NotificationLifecycleTests
{
    [Fact]
    public void RecipientKeepsAnOptionalNoActionForeignKeyAndAnUnfilteredIndex()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(Notification))!;
        var foreignKey = Assert.Single(entity.GetForeignKeys(), x =>
            x.PrincipalEntityType.ClrType == typeof(SysUser)
            && x.Properties.Single().Name == nameof(Notification.RecipientSysUserId));

        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Contains(entity.GetIndexes(), x =>
            x.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Notification.RecipientSysUserId) })
            && string.IsNullOrWhiteSpace(x.GetFilter()));
    }

    [Fact]
    public async Task ProcessPersistsEvidenceForAnExistingRecipient()
    {
        await using var db = CreateDbContext();
        var recipient = new SysUser
        {
            Username = "notification-recipient",
            Email = "recipient@example.test",
            DisplayName = "Destinatario de notificación"
        };
        db.SysUsers.Add(recipient);
        await db.SaveChangesAsync();
        var processor = new NotificationJobProcessor(db, new PassThroughSecretProtector());

        var result = await processor.ProcessAsync(CreateRequest(recipient.Id));

        Assert.True(result.Success);
        Assert.Equal("InApp", result.Channel);
        Assert.Equal("Sent", result.Status);
        var stored = await db.Notifications.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(recipient.Id, stored.RecipientSysUserId);
        Assert.Equal("TestEntity", stored.SourceEntityType);
        Assert.Equal(42, stored.SourceEntityId);
        Assert.False(stored.IsDeleted);
    }

    [Fact]
    public async Task ProcessRejectsMissingOrDeletedRecipientsBeforeCreatingEvidence()
    {
        await using var db = CreateDbContext();
        var deletedRecipient = new SysUser
        {
            Username = "deleted-notification-recipient",
            Email = "deleted@example.test",
            DisplayName = "Destinatario eliminado",
            IsDeleted = true
        };
        db.SysUsers.Add(deletedRecipient);
        await db.SaveChangesAsync();
        var processor = new NotificationJobProcessor(db, new PassThroughSecretProtector());

        var missing = await Assert.ThrowsAsync<SataxisExecutionException>(() => processor.ProcessAsync(CreateRequest(long.MaxValue)));
        var deleted = await Assert.ThrowsAsync<SataxisExecutionException>(() => processor.ProcessAsync(CreateRequest(deletedRecipient.Id)));

        Assert.Equal("NOTIFICATION_RECIPIENT_UNAVAILABLE", missing.ErrorCode);
        Assert.False(missing.Retryable);
        Assert.Equal("NOTIFICATION_RECIPIENT_UNAVAILABLE", deleted.ErrorCode);
        Assert.False(deleted.Retryable);
        Assert.Empty(await db.Notifications.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public void NotificationHasNoAdministrativeDeletePolicy()
    {
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(Notification), ExecutionOperationTypes.Delete));
    }

    private static NotificationJobRequest CreateRequest(long? recipientSysUserId)
    {
        return new(
            Channel: "InApp",
            TemplateKey: "notification",
            Subject: "Notificación de prueba",
            Body: "Cuerpo de prueba",
            SourceEntityType: "TestEntity",
            SourceEntityId: 42,
            RecipientSysUserId: recipientSysUserId,
            Variables: new Dictionary<string, string>());
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"notification-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed class PassThroughSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value)
        {
            return false;
        }
        public string Protect(string? plainText)
        {
            return plainText ?? string.Empty;
        }
        public string Unprotect(string? protectedOrPlainText)
        {
            return protectedOrPlainText ?? string.Empty;
        }
    }
}

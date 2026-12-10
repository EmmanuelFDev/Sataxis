using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Theory]
    [InlineData("default", "_pr1")]
    [InlineData("Demo", "")]
    public async Task ManualAccountPermissionsHaveExactRecipientsInEveryTestSet(string setIdentifier, string suffix)
    {
        await using var fixture = await TestFixture.CreateAsync(includeDemo: true);
        var loaded = await fixture.TestData.LoadAsync("Validar receptoras de asignaciones manuales", setIdentifier: setIdentifier);
        fixture.Db.ChangeTracker.Clear();
        await AssertManualPermissionRecipientMappingsAsync(fixture, suffix);
        Assert.Equal(1, loaded.ScenarioRevision);
        await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
        var recipientCount = await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync();
        var repeated = await fixture.TestData.LoadAsync("Repetir la carga sin duplicar receptoras", setIdentifier: setIdentifier);
        Assert.Equal(loaded.TotalRecords, repeated.TotalRecords);
        Assert.Equal(recipientCount, await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync());
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task ManualRecipientsLoadRemoveAndReloadPreserveUnrelatedHistoryAcrossAllTestSetsSql()
    {
        foreach (var (setIdentifier, suffix) in new[] { ("default", "_pr1"), ("Demo", "") })
        {
            const string prefix = "SATAxisDemoOriginTest_";
            var databaseName = prefix + Guid.NewGuid().ToString("N");
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(
                $"Server=localhost;Database={databaseName};Integrated Security=True;Encrypt=False",
                sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            try
            {
                await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includeDemo: true);
                var history = new AuditLog { Action = "UnrelatedManualRecipientTestHistory", Message = "Historia ajena al set", CorrelationId = Guid.NewGuid().ToString("D") };
                fixture.Db.AuditLogs.Add(history);
                await fixture.Db.SaveChangesAsync();
                var historyId = history.Id;
                var historyVersion = history.RowVersion.ToArray();
                var loaded = await fixture.TestData.LoadAsync("Cargar receptoras manuales en SQL aislado", setIdentifier: setIdentifier);
                fixture.Db.ChangeTracker.Clear();
                var directory = await ExternalDirectoryConfiguration.ReadStateAsync(fixture.Db, default);
                Assert.False(directory.Enabled);
                Assert.Null(directory.ConnectionId);
                Assert.False(directory.AutoProvisionUsers);
                await AssertManualPermissionRecipientMappingsAsync(fixture, suffix);
                var accountIds = await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync();
                var recipientCount = await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync();
                var recipient = await fixture.Db.SysUsers.Where(x => x.Username != "admin" && x.PersonId.HasValue).OrderBy(x => x.Id).FirstAsync();
                var recipientId = recipient.Id; var recipientPublicId = recipient.PublicId;
                var occurrence = new NotificationOccurrence { EventKey = "historia-destinatario-194", SourceType = "History", SourceId = Guid.NewGuid(),
                    Kind = "ProcessResult", Title = "Historia del destinatario", PermissionModule = "system-parameters", OccurredAt = DateTimeOffset.UtcNow };
                fixture.Db.Add(occurrence); await fixture.Db.SaveChangesAsync();
                var receipt = new UserNotification { NotificationOccurrenceId = occurrence.Id, RecipientSysUserId = recipientId,
                    IsRead = true, ReadAt = DateTimeOffset.UtcNow, IsArchived = true };
                fixture.Db.Add(receipt); await fixture.Db.SaveChangesAsync();
                var receiptId = receipt.PublicId; var receiptVersion = receipt.RowVersion.ToArray();
                await AssertAgileCatalogAndRecipientsAsync(fixture.Db, suffix.ToUpperInvariant());
                var repeated = await fixture.TestData.LoadAsync("Repetir el set sin duplicar receptoras", setIdentifier: setIdentifier);
                Assert.Equal(loaded.TotalRecords, repeated.TotalRecords);
                var selectedConnection = await fixture.Db.TechnicalConnections.FirstAsync(x => x.Type == "ActiveDirectoryLdap");
                var reference = new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = selectedConnection.PublicId.ToString() };
                fixture.Db.SystemParameters.Add(reference);
                await fixture.Db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.TestData.RemoveAsync("No retirar la conexión de autenticación", setIdentifier: setIdentifier));
                fixture.Db.ChangeTracker.Clear();
                Assert.Equal(accountIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());
                reference = await fixture.Db.SystemParameters.SingleAsync(x => x.Key == ExternalDirectoryConfiguration.ConnectionKey);
                reference.Value = string.Empty;
                await fixture.Db.SaveChangesAsync();
                var removed = await fixture.TestData.RemoveAsync("Retirar el set con sus receptoras manuales", setIdentifier: setIdentifier);
                Assert.False(removed.IsLoaded);
                fixture.Db.ChangeTracker.Clear();
                Assert.Empty(await fixture.Db.Accounts.IgnoreQueryFilters().ToArrayAsync());
                Assert.Empty(await fixture.Db.AccountTechnicalConnections.IgnoreQueryFilters().ToArrayAsync());
                Assert.Empty(await fixture.Db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().ToArrayAsync());
                var retainedUser = await fixture.Db.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == recipientId);
                Assert.True(retainedUser.IsDeleted); Assert.False(retainedUser.IsActive); Assert.Null(retainedUser.PersonId);
                Assert.Empty(await fixture.Db.SysUserRoles.Where(x => x.SysUserId == recipientId).ToArrayAsync());
                await fixture.TestData.LoadAsync("Recargar receptoras manuales sin alterar historia ajena", setIdentifier: setIdentifier);
                fixture.Db.ChangeTracker.Clear();
                await AssertManualPermissionRecipientMappingsAsync(fixture, suffix);
                Assert.Equal(accountIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());
                Assert.Equal(recipientCount, await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync());
                var preserved = await fixture.Db.AuditLogs.SingleAsync(x => x.Id == historyId);
                Assert.Equal(historyVersion, preserved.RowVersion);
                Assert.Equal(history.Message, preserved.Message);
                Assert.Equal(history.CorrelationId, preserved.CorrelationId);
                await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
                var restoredUser = await fixture.Db.SysUsers.SingleAsync(x => x.PublicId == recipientPublicId);
                Assert.Equal(recipientId, restoredUser.Id); Assert.True(restoredUser.IsActive); Assert.NotNull(restoredUser.PersonId);
                Assert.NotEmpty(await fixture.Db.SysUserRoles.Where(x => x.SysUserId == recipientId).ToArrayAsync());
                var preservedReceipt = await fixture.Db.UserNotifications.SingleAsync(x => x.PublicId == receiptId);
                Assert.Equal(receiptVersion, preservedReceipt.RowVersion); Assert.True(preservedReceipt.IsRead); Assert.True(preservedReceipt.IsArchived);
                Assert.Equal(occurrence.PublicId, (await fixture.Db.NotificationOccurrences.SingleAsync(x => x.Id == preservedReceipt.NotificationOccurrenceId)).PublicId);
            }
            finally
            {
                if (!databaseName.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                    throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
                await using var cleanup = new SataxisDbContext(options);
                await cleanup.Database.EnsureDeletedAsync();
            }
        }
    }

    private static async Task AssertManualPermissionRecipientMappingsAsync(TestFixture fixture, string suffix)
    {
        var db = fixture.Db;
        var connector = await db.Connectors.SingleAsync(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL");
        var application = await db.BusinessApplications.SingleAsync(x => x.Code == "SATAXIS-TEST-APP-COMM");
        var binding = await db.BusinessApplicationConnectors.SingleAsync(x =>
            x.BusinessApplicationId == application.Id && x.ConnectorId == connector.Id);
        var missingCases = new[]
        {
            ("SATAXIS-TEST-0030", "tmendezsql"),
            ("SATAXIS-TEST-0092", "jmartinez02sql"),
            ("SATAXIS-TEST-0154", "fsosasql"),
            ("SATAXIS-TEST-0185", "atorressql")
        };
        foreach (var (employeeNumber, username) in missingCases)
        {
            var person = await db.Persons.SingleAsync(x => x.EmployeeNumber == employeeNumber);
            var account = await db.Accounts.SingleAsync(x => x.PersonId == person.Id && x.Username == username + suffix);
            var connection = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == account.Id
                && x.ConnectorId == connector.Id && x.TechnicalConnectionId == connector.TechnicalConnectionId);
            var recipient = Assert.Single(await db.ApplicationConnectorAccountRecipients.Where(x =>
                !x.IsDeleted && x.PersonId == person.Id && x.BusinessApplicationConnectorId == binding.Id).ToArrayAsync());
            Assert.Equal(connection.Id, recipient.AccountTechnicalConnectionId);
            Assert.Equal("Active", recipient.Status);
            Assert.Equal(ApplicationConnectorAccountRecipientSelectionSources.Manual, recipient.SelectionSource);
        }

        var directAssignments = await db.AccountTechnicalPermissionAssignments
            .Where(x => x.SourceSummary == "DemoDirectAssignment").ToArrayAsync();
        Assert.Equal(6, directAssignments.Length);
        foreach (var assignment in directAssignments)
        {
            var account = await db.Accounts.SingleAsync(x => x.Id == assignment.AccountId);
            var connection = await db.AccountTechnicalConnections.SingleAsync(x =>
                x.AccountId == account.Id && x.ConnectorId == connector.Id);
            Assert.Single(await db.ApplicationConnectorAccountRecipients.Where(x => !x.IsDeleted
                && x.PersonId == account.PersonId && x.AccountTechnicalConnectionId == connection.Id
                && x.BusinessApplicationConnectorId == binding.Id && x.Status == "Active").ToArrayAsync());
        }

        Assert.Equal(517, await db.Accounts.CountAsync());
        var profiles = await (from user in db.SysUsers
            join person in db.Persons on user.PersonId equals (long?)person.Id
            select new { user.Username, user.Email, user.DisplayName, PersonEmail = person.Email,
                PersonName = (person.FirstName + " " + person.LastName).Trim() }).ToListAsync();
        Assert.Equal(3, profiles.Count);
        Assert.All(profiles, profile => { Assert.Equal(profile.PersonEmail, profile.Email); Assert.Equal(profile.PersonName, profile.DisplayName); });
        Assert.Contains(profiles, profile => profile.Username == "admin" && profile.DisplayName == "Ana Acosta");
    }
}

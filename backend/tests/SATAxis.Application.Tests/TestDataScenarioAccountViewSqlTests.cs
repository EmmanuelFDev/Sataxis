using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    public async Task AccountViewReadsOnlyTheSelectedAccountFromAnIsolatedSqlDatabase()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(new SqlConnectionStringBuilder
            {
                DataSource = "localhost",
                InitialCatalog = databaseName,
                IntegratedSecurity = true,
                Encrypt = false,
                ConnectTimeout = 10
            }.ConnectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Consultar la ficha de Cuenta en SQL aislado");
            var recipient = await fixture.Db.ApplicationConnectorAccountRecipients
                .AsNoTracking()
                .Where(item => !item.IsDeleted && item.Status == "Active")
                .Select(item => new
                {
                    item.AccountTechnicalConnection.AccountId,
                    item.PersonId
                })
                .FirstAsync();
            var account = await fixture.Db.Accounts.AsNoTracking()
                .SingleAsync(item => item.Id == recipient.AccountId);
            var person = await fixture.Db.Persons.AsNoTracking()
                .SingleAsync(item => item.Id == recipient.PersonId);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(
                fixture.Db,
                new EffectiveAccessCalculationService(fixture.Db),
                new AccessGovernancePolicyService(fixture.Db),
                new NullAuditWriter());
            var controller = new AccountViewDetailController(
                new AccessCatalogPublicBoundaryService(fixture.Db), recipients);

            var response = await controller.Get(account.PublicId, CancellationToken.None);
            var result = Assert.IsType<OkObjectResult>(response.Result);
            var detail = Assert.IsType<AccountViewDetailResponse>(result.Value);
            Assert.Equal(account.PublicId, detail.Detail.Account.Id);
            Assert.True(detail.HasPerson);
            Assert.NotEmpty(detail.Items);
            Assert.All(detail.Items, item => Assert.Equal(account.PublicId, item.AccountId));
            Assert.All(detail.Groups, group => Assert.NotEqual(Guid.Empty, group.ConnectorId));

            var workspaceResponse = await recipients.GetAsync(person.PublicId);
            var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(workspaceResponse.Value);
            Assert.Equal(workspace.Items.Count(item => item.AccountId == account.PublicId && item.Status != "Deleted"), detail.Items.Count);
            var expected = AccountViewDetailProjection.Create(
                account.PublicId, detail.Detail.Account.TechnicalPlatformId, workspace);
            Assert.Equal(expected.Select(group => group.ConnectorId),
                detail.Groups.Select(group => group.ConnectorId));
            Assert.Equal(
                expected.SelectMany(group => group.Targets.Select(target =>
                    $"{group.ConnectorId}/{target.Id}/{string.Join(',', target.AccessNames)}")),
                detail.Groups.SelectMany(group => group.Targets.Select(target =>
                    $"{group.ConnectorId}/{target.Id}/{string.Join(',', target.AccessNames)}")));

            var connectionIds = await fixture.Db.ApplicationConnectorAccountRecipients.AsNoTracking()
                .Where(item => !item.IsDeleted && item.AccountTechnicalConnection.AccountId == account.Id)
                .Select(item => item.AccountTechnicalConnectionId).Distinct().ToArrayAsync();
            var connections = await fixture.Db.AccountTechnicalConnections
                .Where(item => connectionIds.Contains(item.Id)).ToArrayAsync();
            foreach (var connection in connections)
                connection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
            await fixture.Db.SaveChangesAsync();
            var pendingResult = Assert.IsType<OkObjectResult>((await controller.Get(account.PublicId, CancellationToken.None)).Result);
            var pendingDetail = Assert.IsType<AccountViewDetailResponse>(pendingResult.Value);
            Assert.All(pendingDetail.Items, item =>
                Assert.DoesNotContain(item.Access, access => access.Classification == "Missing"));

            var otherId = Guid.NewGuid();
            var missing = await controller.Get(otherId, CancellationToken.None);
            Assert.IsType<NotFoundObjectResult>(missing.Result);

            var orphan = new Account
            {
                PublicId = Guid.NewGuid(),
                TechnicalPlatformId = account.TechnicalPlatformId,
                Username = $"sin.persona.{Guid.NewGuid():N}"
            };
            orphan.NormalizeUsername();
            fixture.Db.Accounts.Add(orphan);
            await fixture.Db.SaveChangesAsync();
            var orphanResponse = await controller.Get(orphan.PublicId, CancellationToken.None);
            var orphanResult = Assert.IsType<OkObjectResult>(orphanResponse.Result);
            var orphanDetail = Assert.IsType<AccountViewDetailResponse>(orphanResult.Value);
            Assert.False(orphanDetail.HasPerson);
            Assert.Empty(orphanDetail.Groups);
            Assert.Empty(orphanDetail.Items);

            fixture.Db.ChangeTracker.Clear();
            var deleted = await fixture.Db.Accounts.SingleAsync(item => item.Id == account.Id);
            deleted.IsDeleted = true;
            await fixture.Db.SaveChangesAsync();
            var deletedResponse = await controller.Get(account.PublicId, CancellationToken.None);
            Assert.IsType<NotFoundObjectResult>(deletedResponse.Result);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}

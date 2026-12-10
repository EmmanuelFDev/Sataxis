using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class AccountLaborRoleResponsibilityRemovalTests
{
    [Fact]
    public void AccountAndLaborRoleContractsDoNotExposeAResponsiblePerson()
    {
        Type[] contracts =
        [
            typeof(Account), typeof(LaborRole), typeof(SaveAccountRequest),
            typeof(AccountResponse), typeof(LaborRoleResponse),
            typeof(AccountDynamicQueryDto), typeof(LaborRoleDynamicQueryDto)
        ];
        foreach (var contract in contracts)
        {
            Assert.Null(contract.GetProperty("OwnerPersonId"));
            Assert.Null(contract.GetProperty("OwnerPerson"));
        }
        Assert.NotNull(typeof(Account).GetProperty(nameof(Account.PersonId)));
        Assert.NotNull(typeof(AccountResponse).GetProperty(nameof(AccountResponse.PersonId)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialSqlSchemaRemovesOnlyAccountAndLaborRoleResponsibilities()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();

        var columns = await db.Database.SqlQueryRaw<string>("""
            SELECT t.name + '.' + c.name AS [Value]
            FROM sys.tables t
            INNER JOIN sys.columns c ON c.object_id = t.object_id
            WHERE SCHEMA_NAME(t.schema_id) = N'sataxis'
              AND t.name IN (N'Account', N'LaborRole', N'CertificationCampaign', N'SecurityMatrix')
              AND c.name IN (N'OwnerPersonId', N'PersonId')
            """).ToArrayAsync();
        Assert.Equal(new[] { "Account.PersonId", "CertificationCampaign.OwnerPersonId", "SecurityMatrix.OwnerPersonId" }, columns.Order());

        foreach (var type in new[] { typeof(Account), typeof(LaborRole) })
        {
            var entity = db.Model.FindEntityType(type)!;
            Assert.Null(entity.FindProperty("OwnerPersonId"));
            Assert.Null(entity.FindNavigation("OwnerPerson"));
        }
        Assert.False(db.Database.HasPendingModelChanges());
    }
}

using Microsoft.EntityFrameworkCore;

namespace SATAxis.Application.Tests;

public sealed class OperationReasonSchemaSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task InitialSchemaStoresTheFullOperationReasonInMovementAndAccountSources()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        foreach (var (table, column) in new[]
        {
            ("PersonOrganizationalMovement", "Reason"),
            ("AccountTechnicalRoleAssignmentSource", "Reason"),
            ("AccountTechnicalRoleAssignmentSource", "ClosureReason"),
            ("AccountTechnicalPermissionAssignmentSource", "Reason"),
            ("AccountTechnicalPermissionAssignmentSource", "ClosureReason")
        })
        {
            var maxLength = await db.Database.SqlQueryRaw<int>(
                "SELECT CHARACTER_MAXIMUM_LENGTH AS [Value] FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_SCHEMA = 'sataxis' AND TABLE_NAME = {0} AND COLUMN_NAME = {1}",
                table, column).SingleAsync();
            Assert.Equal(4000, maxLength);
        }
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task EquivalentMatrixValidityDoesNotCreateOrExpandAGovernedChange(bool rename)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        seed.Matrix.EffectiveTo = seed.Matrix.EffectiveFrom!.Value.AddDays(5); await db.SaveChangesAsync();
        var before = await new MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
        var version = before.RowVersion.ToArray(); var audits = await db.AuditLogs.CountAsync();
        var request = new PutSecurityMatrixRequest
        {
            RowVersion = before.RowVersion, Code = before.Code, Name = rename ? "Nombre solicitado" : before.Name,
            Description = before.Description, MatrixType = before.MatrixType, TechnicalPlatformId = before.TechnicalPlatformId,
            BusinessApplicationId = before.BusinessApplicationId, OrganizationUnitId = before.OrganizationUnitId,
            OwnerPersonId = before.OwnerPersonId, Notes = before.Notes,
            EffectiveFrom = before.EffectiveFrom!.Value.ToOffset(TimeSpan.FromHours(-3)),
            EffectiveTo = before.EffectiveTo!.Value.ToOffset(TimeSpan.FromHours(14)),
            OperationReason = "Revisar vigencia de matriz de prueba."
        };
        var response = await Service(db, seed.Requester).UpdateDefinitionAsync(before.Id, request);
        Assert.NotNull(response.Value);
        Assert.Equal(rename, response.Value.GovernedTask is not null);
        await using var verify = fixture.CreateContext();
        var unchanged = await verify.SecurityMatrices.SingleAsync();
        Assert.Equal(version, unchanged.RowVersion);
        Assert.Equal(before.Name, unchanged.Name);
        Assert.Equal(before.EffectiveFrom, unchanged.EffectiveFrom);
        Assert.Equal(before.EffectiveTo, unchanged.EffectiveTo);
        if (rename)
        {
            var task = await verify.ExecutionQueueItems.SingleAsync();
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var intent = payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(intent); Assert.Equal(new[] { "name" }, intent.ChangedProperties);
        }
        else
        {
            Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
            Assert.Empty(await verify.UserNotifications.ToArrayAsync());
            Assert.Equal(audits, await verify.AuditLogs.CountAsync());
        }
    }
}

using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessExceptionScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ExceptionsReadOnlyRelatedReferencesKeepItemPrecedenceAndExactAccountsWithoutLargeBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "EXC-P", FirstName = "Persona", EmploymentStatus = "Active" };
        var other = new Person { EmployeeNumber = "EXC-O", FirstName = "Otra Persona", EmploymentStatus = "Active" };
        var user = new SysUser { Username = "aprueba-excepcion", IsActive = true };
        var platform = new TechnicalPlatform { Code = "EXC-P", Name = "Plataforma" };
        var role = new TechnicalRole { Code = "EXC-R", Name = "Rol exceptuado", Status = "Active" };
        var campaign = new CertificationCampaign { Code = "EXC-C", Name = "Campaña" };
        setup.AddRange(person, other, user, platform, role, campaign); await setup.SaveChangesAsync();
        var first = new Account { Username = "cuenta-uno", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        var second = new Account { Username = "cuenta-dos", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id };
        setup.AddRange(first, second, run); await setup.SaveChangesAsync();
        var item = new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = 1,
            PersonId = person.Id, AccountId = first.Id, TechnicalRoleId = role.Id, AccessDisplayName = "Rol histórico",
            AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new { detail = new string('x', 6_100_000) })
        };
        var deviation = new AccessDeviation { DeviationNumber = "EXC-DEV", PersonId = person.Id, AccountId = second.Id,
            TechnicalRoleId = role.Id, Description = new string('x', 6_100_000) };
        var unrelated = new AccessDeviation { DeviationNumber = "EXC-AJENO", PersonId = other.Id, TechnicalRoleId = role.Id };
        setup.AddRange(item, deviation, unrelated); await setup.SaveChangesAsync();
        AccessPolicyException Exception(long? itemId, long? deviationId) => new()
        {
            CertificationItemId = itemId, AccessDeviationId = deviationId, ApprovedBySysUserId = user.Id,
            ExpiresAt = now.AddDays(10), Status = "Active", Justification = "Excepción autorizada"
        };
        setup.AddRange(Exception(item.Id, deviation.Id), Exception(null, deviation.Id));
        var expired = Exception(item.Id, null); expired.ExpiresAt = now.AddDays(-1);
        var unapproved = Exception(item.Id, null); unapproved.ApprovedBySysUserId = null;
        setup.AddRange(expired, unapproved);
        setup.AddRange(Enumerable.Range(0, 5000).Select(_ =>
        {
            var value = Exception(null, unrelated.Id); value.Justification = new string('y', 2000); return value;
        }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        using (ReportReadBudget.Begin())
        {
            var result = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, now);
            var access = Assert.Single(result!.Roles, value => value.AccessId == role.Id);
            Assert.Equal(2, access.ExpectedOrigins.Count);
            Assert.Equal(new long?[] { first.Id, second.Id }, access.ExpectedOrigins.Select(origin => origin.AccountId).Order().ToArray());
            Assert.All(access.ExpectedOrigins, origin => Assert.Equal("AuthorizedException", origin.SourceType));
        }
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "No transferir excepciones ajenas ni los cuerpos históricos de los ítems y desvíos.");
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db), [person.Id], now);
        deviation.AccountId = null; await setup.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, now));
        Assert.Contains("no identifica la Cuenta del desvío", error.Message);
        var batchError = await Assert.ThrowsAsync<InvalidOperationException>(() => new EffectiveAccessCalculationService(db)
            .CalculateRootKeysForReportAsync([person.Id], now, CancellationToken.None));
        Assert.Equal(error.Message, batchError.Message);
    }
}

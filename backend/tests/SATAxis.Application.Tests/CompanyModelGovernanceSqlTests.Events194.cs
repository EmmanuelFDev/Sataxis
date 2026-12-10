using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyAttributeFactHasParityAndDoesNotExposeItsFiscalDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup);
        foreach (var queued in new[] { false, true })
        {
            await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
            var policy = await db.ActionGovernancePolicies.SingleAsync();
            policy.ExecutionMode = queued ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; await db.SaveChangesAsync();
            var company = await db.Companies.SingleAsync(row => row.Id == data.Company.Id);
            var expectedName = queued ? "Empresa por tareas" : "Empresa directa";
            var request = new PutCompanyRequest { RowVersion = company.RowVersion, Code = company.Code, Name = expectedName,
                LegalName = company.LegalName, TaxId = company.TaxId, Description = company.Description,
                OperationReason = "Motivo institucional privado" };
            var service = Service(db, data.Requester);
            if (queued) await service.SaveAsync(company.PublicId, request);
            else await service.SaveLocalAsync(company.PublicId, request, Guid.NewGuid(), default);
            if (queued)
            {
                Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Reference == expectedName));
                var task = await db.ExecutionQueueItems.SingleAsync(item => !item.FinishedAt.HasValue);
                task.Status = "Running"; await db.SaveChangesAsync();
                await Service(db, data.Requester).ApplyByInternalTaskIdAsync(task.Id);
                await Service(db, data.Requester).ApplyByInternalTaskIdAsync(task.Id);
                db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.Id);
                task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            }
            company = await db.Companies.SingleAsync(row => row.Id == data.Company.Id);
            if (queued) await service.SaveAsync(company.PublicId, Request(company));
            else
            {
                await service.SaveLocalAsync(company.PublicId, Request(company), Guid.NewGuid(), default);
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
            }
            var fact = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Reference == expectedName && notice.Kind == "ProcessResult").ToArrayAsync());
            Assert.Equal(CatalogModelNotice.SourceType, fact.SourceType);
            Assert.DoesNotContain("privado", fact.Summary); Assert.DoesNotContain(company.LegalName, fact.Summary);
            var copy = Assert.Single(await db.UserNotifications.Where(row => row.NotificationOccurrenceId == fact.Id).ToArrayAsync());
            Assert.Equal(data.Requester.Id, copy.RecipientSysUserId);
        }
    }
}

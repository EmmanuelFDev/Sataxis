using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ModelReservationMatrixSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnreadableProcessStillProtectsCompanyButAllowsAnUnrelatedReport()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var pending = new ModelChangeRequest { EntityType = nameof(BusinessProcess), EntityId = 21,
                Status = ModelChangeRequestStatuses.PendingApproval, PayloadJson = "{}" };
            db.Add(pending);
            foreach (var json in new[] { "{}", "{", """{"modelAdmission":{"version":5}}""" })
            {
                pending.PayloadJson = json;
                await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(ReportDefinition), 21, default);
                foreach (var type in new[] { nameof(Company), nameof(BusinessProcess) })
                    await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                        ModelChangeAdmissionGuard.RequireWriteAsync(db, type, 21, default));
            }
            await tx.RollbackAsync();
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyIdentityAndFullReferencesAdmitTheSameEditsInEitherOrder()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "P195", Name = "Empresa" };
        db.Add(company);
        await db.SaveChangesAsync();
        var after = JsonSerializer.Serialize(new { companyId = company.PublicId });
        var edit = new PrepareEntityAccessChangeTaskRequest(nameof(Company), company.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, ExecutionOperationTypes.UpdateAttributes,
            "Editar Empresa", null, "{}", "{}", [], UpdateIntent: new(["name"], ["name"]));
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            foreach (var type in new[] { nameof(BusinessProcess), nameof(OrganizationUnitType), nameof(CostCenter), nameof(OrganizationUnit) })
            foreach (var projected in new[] { false, true })
            foreach (var reverse in new[] { false, true })
            {
                db.ChangeTracker.Clear();
                var owner = edit with
                {
                    EntityType = type, EntityId = 71, BeforeJson = after, AfterJson = after,
                    OperationVariant = type == nameof(OrganizationUnit) ? "OrganizationUnitModel" : "CatalogDefinition",
                    ModelDefinitionJson = JsonSerializer.Serialize(new { identityOnly = projected })
                };
                var first = reverse ? edit : owner;
                var second = reverse ? owner : edit;
                var evidence = await ModelChangeAdmissionGuard.RequireProposalAsync(db, first, default, true);
                Assert.Contains(evidence.Scopes, x => x.EntityType == nameof(Company) && x.EntityId == company.Id && x.Writes == reverse);
                // El registro añadido dentro de la transacción también debe proteger la operación inversa.
                var pending = new ModelChangeRequest
                {
                    EntityType = first.EntityType, EntityId = first.EntityId, Status = ModelChangeRequestStatuses.PendingApproval,
                    OperationType = first.OperationType, PayloadJson = JsonSerializer.Serialize(new { modelAdmission = evidence })
                };
                db.Add(pending);
                Task<ModelChangeAdmissionEvidence> Admit() => ModelChangeAdmissionGuard.RequireProposalAsync(db, second, default, true);
                if (projected && type != nameof(OrganizationUnit))
                {
                    await Admit();
                    var incompatible = reverse ? second with { ModelDefinitionJson = "{}" }
                        : second with { OperationType = ExecutionOperationTypes.Delete, UpdateIntent = null };
                    await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                        ModelChangeAdmissionGuard.RequireProposalAsync(db, incompatible, default));
                }
                else
                {
                    var error = await Assert.ThrowsAsync<ResourceVersionConflictException>(Admit);
                    Assert.Equal(pending.PublicId, error.Blocker?.Id);
                }
                db.Entry(pending).State = EntityState.Detached;
                await Admit();
            }
            await tx.RollbackAsync();
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OnlyAnAccountNotesEditReadsItsHolderWithoutTakingTheEntirePerson()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "P195", FirstName = "Ana", LastName = "Paz" };
        var platform = new TechnicalPlatform { Code = "T195", Name = "Prueba" };
        db.AddRange(person, platform);
        await db.SaveChangesAsync();
        var account = new Account { Username = "qa195", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        db.Add(account);
        await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var note = new PrepareEntityAccessChangeTaskRequest(nameof(Account), account.Id,
                ExecutionQueueTypes.OperationalCatalogLifecycle, ExecutionOperationTypes.UpdateAttributes, "Notas",
                null, "{}", "{}", [], OperationVariant: LocalDescriptiveModelChange.Variant, UpdateIntent: new(["notes"], ["notes"]));
            var holder = new ModelChangeAdmissionScope(nameof(Person), person.Id, false, "account-holder");
            var otherAccount = new ModelChangeAdmissionScope(nameof(Account), account.Id, true);
            var evidence = await ModelChangeAdmissionGuard.RequireProposalAsync(db, note, default);
            Assert.Contains(holder, evidence.Scopes);
            Assert.Contains(otherAccount, evidence.Scopes);
            Assert.False(ModelChangeAdmissionGuard.Conflicts(holder, holder with { Writes = true, Projection = "person-notes" }));
            Assert.False(ModelChangeAdmissionGuard.Conflicts(holder with { Writes = true, Projection = "person-contact" }, holder));
            Assert.True(ModelChangeAdmissionGuard.Conflicts(holder, holder with { Writes = true, Projection = null }));
            foreach (var change in new[] { note with { UpdateIntent = new(["notes", "username"], ["notes", "username"]) },
                note with { OperationVariant = null }, note with { PersonIds = [person.Id] } })
            {
                var full = await ModelChangeAdmissionGuard.RequireProposalAsync(db, change, default);
                Assert.Contains(full.Scopes, x => x.EntityType == nameof(Person) && x.EntityId == person.Id && x.Writes);
            }
            await tx.RollbackAsync();
        });
    }
}

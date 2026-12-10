using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileCatalogProfileSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TribeDescriptionAndNameKeepBothApprovalsAndRejectOverlappingEdits()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var owner = new Person { EmployeeNumber = "TR195", FirstName = "Ana", LastName = "Paz" };
        var reviewer = new Person { EmployeeNumber = "RT195", FirstName = "Eva", LastName = "Paz" };
        var approver = new SysUser { Username = "voto195", DisplayName = "Aprobar", IsActive = true };
        var admin = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        db.AddRange(owner, reviewer, approver, admin);
        await db.SaveChangesAsync();
        approver.PersonId = reviewer.Id;
        var tribe = new AgileTribe { Code = "T195", Name = "Original", Description = "Inicial", TribeOwnerPersonId = owner.Id };
        db.AddRange(tribe, new SysUserRole { SysUserId = approver.Id, SysRoleId = admin.Id },
            new ActionGovernancePolicy { Code = "V195", Name = "Revisar Tribe", EntityType = nameof(AgileTribe),
                OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();

        async Task<Guid> Submit(string name, string description)
        {
            await using var submit = fixture.CreateContext();
            var audit = PartialUpdateSqlFixture.Audit(submit);
            var requester = actor.ForSubmission();
            var editor = new AgileEnterpriseService(submit, new AccessChangeTaskApplicationService(submit, requester, audit: audit), audit, requester);
            var result = await editor.SaveStructureAsync("Tribe", tribe.PublicId,
                new(tribe.Code, name, description, null, tribe.Status, tribe.StartDate, tribe.EndDate, null, owner.PublicId,
                    null, null, null, null, Convert.ToBase64String(tribe.RowVersion), "Editar Tribe"));
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, result.GovernedTask!.ApplicationStatus);
            return result.GovernedTask.Id;
        }

        var name = await Submit("Revisada", tribe.Description!);
        var description = await Submit(tribe.Name, "Texto revisado");
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => Submit("Superpuesta", tribe.Description!));
        foreach (var id in new[] { description, name })
        {
            await using var vote = fixture.CreateContext();
            var workflow = await vote.ApprovalWorkflows.SingleAsync(x => x.SourceId == id);
            var service = new AccessChangeTaskApplicationService(vote, new LocalModelChangeTestActor(approver), audit: PartialUpdateSqlFixture.Audit(vote));
            AssertApplied(Assert.IsType<AccessChangeTaskDto>((await service.ApproveAsync(id, new("Aprobar cambio", workflow.PublicId))).Value));
        }
        var saved = await db.Set<AgileTribe>().AsNoTracking().SingleAsync(x => x.Id == tribe.Id);
        Assert.Equal("Revisada", saved.Name);
        Assert.Equal("Texto revisado", saved.Description);
        Assert.Equal(owner.Id, saved.TribeOwnerPersonId);
        Assert.Equal(2, await db.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileProfilesApplyLocallyWithoutChangingScheduleAndMixedValidityStillUsesWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        AgileEnterpriseService Submit()
        {
            var submission = actor.ForSubmission();
            return new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, submission, audit: audit), audit, submission);
        }
        var chapter = new AgileChapter { Code = "CH", Name = "Chapter de prueba" };
        var guild = new AgileGuild { Code = "GU", Name = "Guild de prueba" };
        var tribe = new AgileTribe { Code = "TR", Name = "Tribe de prueba", EndDate = DateTimeOffset.UtcNow.AddDays(5) };
        var lead = new Person { EmployeeNumber = "CH-LEAD", FirstName = "Ana", LastName = "Chapter" };
        var otherLead = new Person { EmployeeNumber = "GU-LEAD", FirstName = "Luis", LastName = "Guild" };
        var tribeOwner = new Person { EmployeeNumber = "TR-LEAD", FirstName = "Camila", LastName = "Tribe" };
        var newTribeOwner = new Person { EmployeeNumber = "TR-NEXT", FirstName = "Diana", LastName = "Tribe" };
        var productOwner = new Person { EmployeeNumber = "SQ-PROD", FirstName = "Elena", LastName = "Squad" };
        var technicalLead = new Person { EmployeeNumber = "SQ-TECH", FirstName = "Francisco", LastName = "Squad" };
        var functionalOwner = new Person { EmployeeNumber = "SQ-FUNC", FirstName = "Gabriela", LastName = "Squad" };
        var process = new BusinessProcess { Code = "PROCESO-AGILE", Name = "Proceso de prueba", Status = "Active" };
        var role = new AgileRole { Code = "AR", Name = "Rol Agile de prueba", ValidTo = tribe.EndDate };
        var unitType = new OrganizationUnitType { Code = "TIPO-AGILE", Name = "Tipo de prueba" };
        var approver = new SysUser { Username = "aprueba-agile", DisplayName = "Aprobador Agile", IsActive = true };
        var adminRole = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        db.AddRange(chapter, guild, lead, otherLead, tribeOwner, newTribeOwner, productOwner, technicalLead,
            functionalOwner, process, role, unitType, approver, adminRole);
        await db.SaveChangesAsync();
        approver.PersonId = functionalOwner.Id;
        var sponsor = new OrganizationUnit { Code = "PATROCINIO-AGILE", Name = "Unidad de prueba", OrganizationUnitTypeId = unitType.Id };
        tribe.TribeOwnerPersonId = tribeOwner.Id;
        db.AddRange(tribe, sponsor, new SysUserRole { SysUserId = approver.Id, SysRoleId = adminRole.Id });
        db.Add(new ActionGovernancePolicy
        {
            Code = "APROBAR-TRIBU", Name = "Aprobar perfil de Tribe", EntityType = nameof(AgileTribe),
            OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }]
        });
        await db.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SQ", Name = "Squad de prueba", TribeId = tribe.Id,
            ProductOwnerPersonId = productOwner.Id, TechnicalLeadPersonId = technicalLead.Id, EndDate = tribe.EndDate };
        db.Add(squad);
        await db.SaveChangesAsync();

        var chapterUpdate = await Submit().SaveStructureAsync("Chapter", chapter.PublicId,
            new("CH-2", chapter.Name, chapter.Description, null, chapter.Status, null, null, null, lead.PublicId,
                null, null, null, null, Convert.ToBase64String(chapter.RowVersion), "Cambiar responsable"));
        AssertApplied(chapterUpdate.GovernedTask);
        Assert.Equal(lead.PublicId, chapterUpdate.OwnerPersonId);
        Assert.Equal("CH-2", chapterUpdate.Code);

        var guildUpdate = await Submit().SaveStructureAsync("Guild", guild.PublicId,
            new(guild.Code, guild.Name, guild.Description, null, guild.Status, null, null, null, otherLead.PublicId,
                null, null, null, null, Convert.ToBase64String(guild.RowVersion), "Cambiar responsable"));
        AssertApplied(guildUpdate.GovernedTask);
        Assert.Equal(otherLead.PublicId, guildUpdate.OwnerPersonId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());

        var tribeEditor = Submit();
        var tribePending = await tribeEditor.SaveStructureAsync("Tribe", tribe.PublicId,
            new("TR-2", "Nuevo nombre", "Descripción nueva", null, tribe.Status, tribe.StartDate, tribe.EndDate,
                null, newTribeOwner.PublicId, null, null, null, sponsor.PublicId, Convert.ToBase64String(tribe.RowVersion), "Editar perfil")
            { BusinessProcessIds = [process.PublicId] });
        var pending = Assert.IsType<AccessChangeTaskDto>(tribePending.GovernedTask);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, pending.ApplicationStatus);
        Assert.Equal(tribeOwner.PublicId, tribePending.OwnerPersonId);
        Assert.Empty(tribePending.BusinessProcessIds);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        var approval = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == pending.Id);
        var approved = await new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(approver), audit: audit)
            .ApproveAsync(pending.Id, new("Perfil revisado", approval.PublicId));
        AssertApplied(Assert.IsType<AccessChangeTaskDto>(approved.Value));
        var tribeUpdate = Assert.IsType<AgileStructureModel>(await tribeEditor.GetStructureAsync("Tribe", tribe.PublicId));
        Assert.Equal("TR-2", tribeUpdate.Code);
        Assert.Equal("Nuevo nombre", tribeUpdate.Name);
        Assert.Equal(newTribeOwner.PublicId, tribeUpdate.OwnerPersonId);
        Assert.Equal(sponsor.PublicId, tribeUpdate.SponsorOrganizationUnitId);
        Assert.Equal(new[] { process.PublicId }, tribeUpdate.BusinessProcessIds);
        Assert.Equal(tribe.EndDate, tribeUpdate.ValidTo);
        var tribeNotice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(value =>
            value.EventKey == CatalogModelNotice.Key(pending.Id));
        var tribeChanges = NotificationCatalogContext.Read(tribeNotice.ContextJson)!.Changes;
        Assert.Contains(tribeChanges, change => change.Field == "Tribe Owner" && change.Before.Contains(tribeOwner.FullName)
            && change.After.Contains(newTribeOwner.FullName));
        Assert.Contains(tribeChanges, change => change.Field == "Unidad patrocinadora" && change.After.Contains(sponsor.Name));
        Assert.Contains(tribeChanges, change => change.Field == "Procesos de Negocio" && change.After.Contains(process.Name));
        Assert.DoesNotContain(tribeChanges, change => change.Field is "Responsable" or "Estado" or "Fecha de fin");
        var legacy = new NotificationOccurrence
        {
            SourceType = tribeNotice.SourceType, SourceId = tribeNotice.SourceId, ResourceType = tribeNotice.ResourceType,
            Kind = tribeNotice.Kind, EventKey = tribeNotice.EventKey,
            ContextJson = """{"Version":1,"Context":{"Resource":"Tribe de prueba","Changes":[{"Field":"Responsable","Before":"Responsable anterior","After":"Sin valor","AfterHasValue":false}]}}"""
        };
        var legacyPresentation = await NotificationCatalogContext.ReadAppliedAsync(db, legacy, default);
        Assert.Contains(legacyPresentation!.Changes, change => change.Field == "Tribe Owner");
        Assert.DoesNotContain(legacyPresentation.Changes, change => change.Field == "Responsable");
        Assert.Contains("Responsable anterior", legacy.ContextJson);

        var squadUpdate = await Submit().SaveStructureAsync("Squad", squad.PublicId,
            new("SQ-2", "Squad renombrado", null, "Objetivo nuevo", squad.Status, squad.StartDate, squad.EndDate,
                tribe.PublicId, null, productOwner.PublicId, technicalLead.PublicId, functionalOwner.PublicId, null,
                Convert.ToBase64String(squad.RowVersion), "Editar perfil"));
        AssertApplied(squadUpdate.GovernedTask);
        Assert.Equal("Objetivo nuevo", squadUpdate.Objective);
        Assert.Equal(functionalOwner.PublicId, squadUpdate.FunctionalOwnerPersonId);
        Assert.Equal(tribe.PublicId, squadUpdate.TribeId);
        var squadNotice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(value =>
            value.EventKey == CatalogModelNotice.Key(squadUpdate.GovernedTask!.Id));
        var squadChanges = NotificationCatalogContext.Read(squadNotice.ContextJson)!.Changes;
        Assert.Contains(squadChanges, change => change.Field == "Objetivo" && change.After == "Objetivo nuevo");
        Assert.Contains(squadChanges, change => change.Field == "Responsable funcional");
        Assert.DoesNotContain(squadChanges, change => change.Field is "Tribe" or "Estado" or "Líder técnico" or "Responsable de producto");
        db.Add(new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id });
        await db.SaveChangesAsync();

        var roleUpdate = await Submit().SaveRoleModelAsync(role.PublicId,
            new(role.Code, "Rol renombrado", "Descripción nueva", role.Status, role.ValidFrom, role.ValidTo,
                "Editar perfil") { RowVersion = Convert.ToBase64String(role.RowVersion) });
        AssertApplied(roleUpdate.GovernedTask);
        Assert.Equal("Rol renombrado", roleUpdate.Name);
        Assert.Equal("Descripción nueva", roleUpdate.Description);
        var roleNotice = await db.UserNotifications.AsNoTracking().SingleAsync(row => row.RecipientSysUserId == approver.Id
            && row.Occurrence.SourceType == "Catalog" && row.Occurrence.ResourceId == role.PublicId);
        Assert.Contains("funcional de Squad", roleNotice.ReceiptReason);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        var localRequests = await db.ModelChangeRequests.AsNoTracking().Include(row => row.Snapshot).ToArrayAsync();
        Assert.Equal(5, localRequests.Length);
        Assert.All(localRequests, row =>
        {
            Assert.Null(row.ExecutionQueueItemId);
            Assert.NotEqual(row.Snapshot.BeforeJson, row.Snapshot.AfterJson);
            Assert.NotNull(row.Snapshot.EffectiveSnapshotHash);
        });

        var mixed = await Submit().SaveStructureAsync("Tribe", tribe.PublicId,
            AgileStructureUpdateContract.FromModel(tribeUpdate) with { Name = "Cambio mixto", ValidTo = tribeUpdate.ValidTo!.Value.AddDays(1), Reason = "Extender vigencia" });
        Assert.Null(mixed.GovernedTask);
        Assert.Equal("Nuevo nombre", mixed.Name);
        Assert.Equal(tribeUpdate.ValidTo, mixed.ValidTo);
        Assert.Equal(ExecutionQueueTypes.AgileStructureModelApplication, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).JobType);
    }

    private static void AssertApplied(AccessChangeTaskDto? result)
    {
        var receipt = Assert.IsType<AccessChangeTaskDto>(result);
        Assert.True(receipt.ApplicationStatus == ModelChangeRequestStatuses.Applied, receipt.ErrorMessage);
    }
}

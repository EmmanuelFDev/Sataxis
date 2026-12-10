using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class ContextualApproverTests
{
    [Fact]
    public async Task AnUnavailableAlternativeInAnAnyLevelDoesNotBlockAnEligibleAlternative()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var active = new SysUser { Username = "control", Email = "control@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(active, role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = active.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();

        var levels = new[] { new ApprovalLevelDefinition { DecisionMode = ApprovalDecisionModes.Any,
            Approvers = [new() { SourceId = "Position.Responsible" }, new() { UserId = active.PublicId }] } };
        var resolution = await new ContextualApproverResolver(db).ResolveFixedModelAsync(levels, null, false, CancellationToken.None);
        Assert.Null(resolution.BlockReason);
        Assert.Equal(1, resolution.RequiredDecisions);
        Assert.Contains(resolution.Obligations, x => x.Diagnostic?.Code == "MissingTarget");
        Assert.Contains(resolution.Obligations, x => x.UserId == active.PublicId);
    }

    [Fact]
    public void ReplacingOneDesignationDoesNotTransferACompletedVoteToAnUnchangedAlternative()
    {
        var ana = Guid.NewGuid();
        var control = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        var voted = new ApprovalObligation(Guid.NewGuid(), 1, ana, null, null, "Ana", []) { Designation = 0 };
        var unchanged = new ApprovalObligation(Guid.NewGuid(), 1, null, control, null, "Control", []) { Designation = 1 };
        var before = new ApprovalLevelDefinition { Approvers = [new() { UserId = ana }, new() { GroupId = control }] };
        var after = new ApprovalLevelDefinition { Approvers = [new() { GroupId = control }, new() { UserId = replacement }] };
        var current = ApprovalContinuityPersistence.PreserveIds(new(false, [voted, unchanged]),
            new(false, [unchanged with { Id = Guid.NewGuid(), Designation = 0 }, voted with { Id = Guid.NewGuid(), UserId = replacement, Designation = 1 }]),
            [before], [after], [new() { ObligationId = voted.Id, Decision = "Approved" }]);
        Assert.Equal(ana, current.Obligations.Single(x => x.Id == voted.Id).UserId);
        Assert.Equal(unchanged.Id, Assert.Single(current.Remaining(new HashSet<Guid> { voted.Id })).Id);
        Assert.True(ApprovalContinuityPersistence.SameStructure([before], [after]));
        Assert.False(ApprovalContinuityPersistence.SameStructure([before], [after with { DecisionMode = ApprovalDecisionModes.Any }]));
    }

    [Fact]
    public async Task AnAccessPolicyKeepsVotesWhenAnApproverChangesAndUnlocksItsStructureAfterApproval()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var first = new SysUser { Username = "funcional", Email = "funcional@example.invalid", IsActive = true };
        var former = new SysUser { Username = "anterior", Email = "anterior@example.invalid", IsActive = true };
        var successor = new SysUser { Username = "nuevo", Email = "nuevo@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(first, former, successor, role);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new[] { first, former, successor }.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
        var policy = new AccessGovernancePolicy { Code = "PA188", Name = "Otorgamiento", Status = "Active", AppliesToGrant = true, AppliesToRevoke = false,
            Flows = [new(Guid.NewGuid(), "Otorgar", ["Grant"], [new() { UserId = first.PublicId }, new() { UserId = former.PublicId }])] };
        db.Add(policy);
        await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "PA-188", Status = AccessRemediationStatuses.PendingApproval,
            RemediationType = "Grant", GovernancePolicyIds = policy.PublicId.ToString(), RequiredApprovalCount = 2, Justification = "Prueba" };
        db.Add(task);
        await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        var service = new ApprovalWorkflowService(db);
        await service.DecideAsync("Access", task.PublicId, new Approver(first), true, "Funcional", CancellationToken.None, flow.PublicId);
        task.ApprovalCount = 1;
        await db.SaveChangesAsync();

        var original = policy.Flows[0];
        policy.Flows = [original with { Levels = [original.Levels[0], original.Levels[1] with { DecisionMode = ApprovalDecisionModes.Any }] }];
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        await db.Entry(policy).ReloadAsync();
        policy.Flows = [original with { Levels = [original.Levels[0], original.Levels[1] with { UserId = successor.PublicId }] }];
        await db.SaveChangesAsync();
        Assert.Equal(2, flow.CurrentLevel);
        Assert.Equal(first.Id, (await db.ApprovalWorkflowDecisions.SingleAsync()).SysUserId);
        Assert.True(await service.IsEligibleAsync(flow, successor.Id, CancellationToken.None));
        Assert.False(await service.IsEligibleAsync(flow, former.Id, CancellationToken.None));

        await service.DecideAsync("Access", task.PublicId, new Approver(successor), true, "Técnica", CancellationToken.None, flow.PublicId);
        task.Status = AccessRemediationStatuses.Approved;
        task.ApprovalCount = 2;
        await db.SaveChangesAsync();
        var edited = policy.Flows[0];
        policy.Flows = [edited with { Levels = [.. edited.Levels, new() { UserId = former.PublicId }] }];
        await db.SaveChangesAsync();
        Assert.Null(await AccessApprovalPolicyValidity.CheckAsync(db, AccessApprovalPolicyState.From(task), flow, CancellationToken.None));
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
    }

    [Fact]
    public void CatalogUsesTheScopeOfEachAccountOperationAndKeepsMovesOrganizational()
    {
        static string[] Selectable(string entity, string operation) => ApprovalResponsibilityCatalog.Options(entity, [operation])
            .Where(option => option.IncompatibleReason is null).Select(option => option.Id).ToArray();

        foreach (var operation in new[] { "UpdateConnectors", "UpdateExternalIdentifier" })
        {
            var options = ApprovalResponsibilityCatalog.Options("BusinessApplication", [operation]);
            Assert.DoesNotContain(options, option => option.Id.EndsWith(".Proposed", StringComparison.Ordinal));
            Assert.Contains("Application.Functional", Selectable("BusinessApplication", operation));
        }
        Assert.Contains("Application.Functional.Proposed", Selectable("BusinessApplication", "Create"));
        Assert.NotNull(Assert.Single(ApprovalResponsibilityCatalog.Options("BusinessApplication", ["Create", "UpdateConnectors"]),
            option => option.Id == "Application.Functional.Proposed").IncompatibleReason);

        foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete", "UpdateConnectors", "SynchronizeAccess" })
        {
            Assert.Contains("Targets.ApplicationFunctional", Selectable("Account", operation));
            Assert.Contains("Targets.ApplicationTechnical", Selectable("Account", operation));
            Assert.Contains("Targets.ConnectorTechnical", Selectable("Account", operation));
        }
        foreach (var source in new[] { "Targets.PlatformTechnical", "Targets.PlatformFunctional", "Targets.PlatformSecurity" })
            Assert.Contains(source, Selectable("Account", "Create"));
        Assert.Contains("Targets.ConnectorTechnical", Selectable("Account", "UpdateOwnership"));
        Assert.DoesNotContain("Targets.ApplicationFunctional", Selectable("Account", "UpdateOwnership"));
        Assert.DoesNotContain(Selectable("Account", "UpdateMainAccount"), source => source.StartsWith("Targets."));
        Assert.Contains("Position.LaborRoleAssignments", Selectable("LaborRole", "ChangeTechnicalComposition"));
        Assert.DoesNotContain("Position.LaborRoleAssignments", Selectable("LaborRole", "UpdateAttributes"));
        Assert.All(Selectable("Person", "MoveOrganizationalPosition"), source =>
            Assert.Matches("^(Unit|Position)\\.", source));
        Assert.DoesNotContain(ApprovalResponsibilityCatalog.Options("Person", ["MoveOrganizationalPosition", "UpdatePrimaryOrganizationalPosition"]),
            option => option.Id.StartsWith("Targets.", StringComparison.Ordinal));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountAndLaborRoleUseOnlyTheResponsiblePeopleOfTheirOwnRelationships()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await fixture.StartAsync(_ => new SATAxis.Api.Controllers.ApprovalResponsibilitiesController());
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var liveOptions = await fixture.Client.GetStringAsync("/api/approval-responsibilities/options?entityType=Account&operations=Create");
        var available = JsonSerializer.Deserialize<ApprovalResponsibilityOption[]>(liveOptions, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Contains(available, option => option.Id == "Targets.PlatformSecurity" && option.IncompatibleReason is null);

        await using var db = fixture.CreateContext();
        var owner = new Person { EmployeeNumber = "188-OWNER", FirstName = "Ana", LastName = "Responsable" };
        var platform = new TechnicalPlatform { Code = "SQL188", Name = "SQL" };
        var role = new LaborRole { Code = "ROL188", Name = "Rol Laboral" };
        var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(admin);
        db.AddRange(owner, platform, role, admin, new SystemParameter { Key = "AllowMultipleSimultaneousPersonFunctions", Value = "true" });
        await db.SaveChangesAsync();

        var user = new SysUser { PersonId = owner.Id, Username = "ana-188", Email = "ana188@example.invalid", IsActive = true };
        var connection = new TechnicalConnection { Code = "SQL188", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        var own = new BusinessApplication { Code = "PROP", Name = "Aplicación propia", FunctionalOwnerPersonId = owner.Id };
        var unrelated = new BusinessApplication { Code = "AJENA", Name = "Aplicación ajena" };
        var account = new Account { Username = "cuenta-188", PersonId = owner.Id, TechnicalPlatformId = platform.Id };
        platform.SecurityOwnerPersonId = owner.Id;
        var position = new Position { Code = "POS188", Name = "Posición asignada", ResponsiblePersonId = owner.Id };
        var otherPosition = new Position { Code = "OTRA188", Name = "Posición inactiva", Status = "Inactive" };
        db.AddRange(user, connection, own, unrelated, account, position, otherPosition);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "C188", Name = "Conector", TechnicalConnectionId = connection.Id, TechnicalOwnerPersonId = owner.Id };
        db.AddRange(connector, new SysUserRole { SysUserId = user.Id, SysRoleId = admin.Id },
            new PositionLaborRole { LaborRoleId = role.Id, PositionId = position.Id },
            new PositionLaborRole { LaborRoleId = role.Id, PositionId = otherPosition.Id });
        await db.SaveChangesAsync();
        var ownLink = new BusinessApplicationConnector { BusinessApplicationId = own.Id, ConnectorId = connector.Id };
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(ownLink, new BusinessApplicationConnector { BusinessApplicationId = unrelated.Id, ConnectorId = connector.Id }, identity);
        await db.SaveChangesAsync();
        db.Add(new ApplicationConnectorAccountRecipient { PersonId = owner.Id, BusinessApplicationConnectorId = ownLink.Id,
            AccountTechnicalConnectionId = identity.Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var resolver = new ContextualApproverResolver(db);
        async Task<string> ResolveAsync(string entityType, long id, string operation, string source, string payload = "{}", string? policyEntity = null)
        {
            var resolution = await resolver.ResolveModelAsync(new() { EntityType = entityType, EntityId = id, PayloadJson = payload },
                new(operation, null, "Política de prueba", null, "Governed", 1, false, [new() { SourceId = source }], policyEntity ?? entityType),
                CancellationToken.None);
            Assert.Null(resolution.BlockReason);
            var obligation = Assert.Single(resolution.Obligations);
            Assert.Equal(user.PublicId, obligation.UserId);
            return Assert.Single(obligation.Responsibilities);
        }
        Assert.Equal($"Application.Functional:{own.Id}", await ResolveAsync("Account", account.Id, "Deactivate", "Targets.ApplicationFunctional"));
        Assert.Equal($"Connector.Technical:{connector.Id}", await ResolveAsync("Account", account.Id, "UpdateOwnership", "Targets.ConnectorTechnical"));
        Assert.Equal($"Position.Responsible:{position.Id}", await ResolveAsync("LaborRole", role.Id, "ChangeTechnicalComposition", "Position.LaborRoleAssignments"));

        var planPayload = JsonSerializer.Serialize(new
        {
            operationVariant = ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant,
            approvalTargetScopes = new[]
            {
                new ModelApprovalTargetScope(new("Account", "Create"), [new(own.Id, connector.Id)]),
                new ModelApprovalTargetScope(new("Account", "UpdateConnectors"), [new(own.Id, connector.Id)])
            }
        });
        Assert.Equal($"Platform.Security:{platform.Id}", await ResolveAsync("Person", owner.Id, "Create", "Targets.PlatformSecurity", planPayload, "Account"));
        Assert.Equal($"Platform.Security:{platform.Id}", await ResolveAsync("Person", owner.Id, "UpdateConnectors", "Platform.Security", planPayload, "Account"));
    }

    [Fact]
    public void SharedFlowShowsIncompatibilityAndAgileUsesTheChosenStructure()
    {
        var options = ApprovalResponsibilityCatalog.Options("OrganizationUnit", ["UpdateAttributes", "Move"]);
        Assert.Null(Assert.Single(options, option => option.Id == "Unit.Responsible").IncompatibleReason);
        Assert.NotNull(Assert.Single(options, option => option.Id == "Unit.ParentDestination").IncompatibleReason);
        var agile = ApprovalResponsibilityCatalog.Options("AgileRole", ["ChangeTechnicalComposition"]);
        Assert.Contains(agile, option => option.Id == ApprovalResponsibilityCatalog.ByStructureType && option.IncompatibleReason is null);
        Assert.Contains(ApprovalResponsibilityCatalog.Options("AgileRole", ["ChangeTechnicalComposition"], "Squad"),
            option => option.Id == "Squad.Technical" && option.IncompatibleReason is null);
        Assert.DoesNotContain(ApprovalResponsibilityCatalog.Options("AgileRole", ["ChangeTechnicalComposition"], "Chapter"),
            option => option.Id == "Squad.Technical" && option.IncompatibleReason is null);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    public async Task FunctionalAndTechnicalResponsibilitiesFromOnePersonRemainDistinct(bool allowMultiple, int? count)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        // La prueba usa una fotografía de funciones ya asignadas bajo el modo permisivo.
        var parameter = new SystemParameter { Key = "AllowMultipleSimultaneousPersonFunctions", Value = "true" };
        var person = new Person { FirstName = "Ana", LastName = "Vera", EmployeeNumber = "001", Email = "ana@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(parameter, person, role);
        await db.SaveChangesAsync();
        var app = new BusinessApplication { Code = "PAGOS", Name = "Pagos", FunctionalOwnerPersonId = person.Id, TechnicalOwnerPersonId = person.Id };
        var user = new SysUser { PersonId = person.Id, Username = "ana", Email = person.Email, DisplayName = "Ana", IsActive = true };
        db.AddRange(app, user);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        parameter.Value = allowMultiple ? "true" : "false";

        var levels = new List<ApprovalLevelDefinition> {
            new() { SourceId = "Application.Functional", Label = "Responsable funcional" },
            new() { SourceId = "Application.Technical", Label = "Responsable técnico" }
        };
        var requirement = new ModelChangeApprovalRequirement("UpdateAttributes", Guid.NewGuid(), "Pagos", null, "Governed", 2, false, levels, "BusinessApplication");
        var task = new ExecutionQueueItem { EntityType = nameof(BusinessApplication), EntityId = app.Id, PayloadJson = JsonSerializer.Serialize(new { }) };
        var resolution = await new ContextualApproverResolver(db).ResolveModelAsync(task, requirement, CancellationToken.None);
        Assert.Equal(count, resolution.RequiredDecisions);
        if (!allowMultiple)
        {
            Assert.Null(resolution.BlockReason);
            var vote = new ApprovalWorkflowDecision { SysUserId = user.Id, ObligationId = resolution.Obligations[0].Id, Decision = "Approved" };
            var later = await ContextualApproverResolver.WithCurrentLevelDiagnosticAsync(db, "Model", resolution,
                2, null, false, [vote], CancellationToken.None);
            Assert.Equal(2, later.Diagnostic?.Level);
            return;
        }
        Assert.All(resolution.Obligations, obligation => Assert.Equal(user.PublicId, obligation.UserId));
        Assert.Equal(2, resolution.Obligations.Select(obligation => Assert.Single(obligation.Responsibilities)).Distinct().Count());

        // Se registra primero la propuesta y después se emiten dos decisiones independientes.
        task.Status = ExecutionQueueStatuses.Paused;
        task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        task.OperationType = ExecutionOperationTypes.UpdateAttributes;
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var workflow = new ApprovalWorkflow
        {
            SourceType = "Model", SourceId = task.PublicId, Levels = levels, Resolution = resolution
        };
        db.ApprovalWorkflows.Add(workflow);
        await db.SaveChangesAsync();
        var service = new ApprovalWorkflowService(db);
        var actor = new Approver(user);
        foreach (var obligation in resolution.Obligations)
        {
            var state = await service.DecisionStateAsync(workflow, user.Id, CancellationToken.None);
            Assert.Equal(obligation.Id, Assert.Single(state.ObligationIds));
            await service.DecideAsync("Model", task.PublicId, actor, true, "", CancellationToken.None,
                workflow.PublicId, obligation.Level, obligation.Id, workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion));
            Assert.Equal(obligation.Level == 1 ? "Pending" : "Approved", workflow.Status);
            await db.SaveChangesAsync();
        }
        var votes = await db.ApprovalWorkflowDecisions.OrderBy(vote => vote.Level).ToArrayAsync();
        Assert.Equal(resolution.Obligations.Select(obligation => (Guid?)obligation.Id), votes.Select(vote => vote.ObligationId));
        Assert.All(votes, vote => Assert.Equal(user.Id, vote.SysUserId));
    }

    [Theory]
    [InlineData("Model", ApprovalDecisionModes.All, true)]
    [InlineData("Model", ApprovalDecisionModes.Any, true)]
    [InlineData("Access", ApprovalDecisionModes.All, true)]
    [InlineData("Access", ApprovalDecisionModes.Any, true)]
    [InlineData("Access", ApprovalDecisionModes.Any, false)]
    public async Task MixedApproversApplyTheSameLevelRuleToModelAndAccess(string sourceType, string mode, bool approve)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var person = new Person { FirstName = "Ana", LastName = "Vera", EmployeeNumber = "001", Email = "ana@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var group = new SysGroup { Code = "AUDITORES", Name = "Auditores", IsActive = true };
        var direct = new SysUser { Username = "aprobador-directo", Email = "directo@example.invalid", IsActive = true };
        var member = new SysUser { Username = "auditor", Email = "auditor@example.invalid", IsActive = true };
        db.AddRange(person, role, group, direct, member);
        await db.SaveChangesAsync();
        var responsible = new SysUser { PersonId = person.Id, Username = "ana", Email = person.Email, IsActive = true };
        var application = new BusinessApplication { Code = "PAGOS", Name = "Pagos", FunctionalOwnerPersonId = person.Id };
        db.AddRange(responsible, application);
        await db.SaveChangesAsync();
        foreach (var user in new[] { direct, member, responsible })
            db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = role.Id });
        db.SysUserGroups.Add(new() { SysUserId = member.Id, SysGroupId = group.Id });
        await db.SaveChangesAsync();
        var model = sourceType == "Model";
        var levels = new List<ApprovalLevelDefinition>
        {
            new()
            {
                DecisionMode = mode,
                Approvers =
                [
                    new() { UserId = direct.PublicId },
                    new() { GroupId = group.PublicId },
                    new() { SourceId = model ? "Application.Functional" : "Targets.ApplicationFunctional" }
                ]
            }
        };
        var payloadOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var expected = mode == ApprovalDecisionModes.Any ? 1 : 3;
        Guid sourceId;
        AccessRemediationTask? accessTask = null;
        ExecutionQueueItem? modelTask = null;
        if (model)
        {
            var operation = ExecutionOperationTypes.UpdateAttributes;
            var policy = Guid.NewGuid();
            var requirement = new ModelChangeApprovalRequirement(operation, policy, "Cambios en Pagos", null,
                "Governed", 1, false, levels, "BusinessApplication");
            modelTask = new()
            {
                EntityType = nameof(BusinessApplication), EntityId = application.Id, Status = ExecutionQueueStatuses.Paused,
                OperationType = operation, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    requiredApprovalCount = 1,
                    operationTypes = new[] { operation },
                    policyScopes = new[] { new ModelChangePolicyScope(nameof(BusinessApplication), operation) },
                    approvalRequirements = new[] { requirement }
                }, payloadOptions)
            };
            db.Add(modelTask);
            sourceId = modelTask.PublicId;
        }
        else
        {
            var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma de prueba" };
            db.Add(platform);
            await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "CX", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "PAGOS-CON", Name = "Conector Pagos", TechnicalConnectionId = connection.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            var policy = new AccessGovernancePolicy
            {
                Code = "PA", Name = "Accesos de Pagos", Status = "Active", AppliesToGrant = true, AppliesToRevoke = false,
                Flows = [new(Guid.NewGuid(), "Otorgamiento", ["Grant"], levels)]
            };
            db.Add(policy);
            await db.SaveChangesAsync();
            accessTask = new()
            {
                Status = AccessRemediationStatuses.PendingApproval, RequiredApprovalCount = 1, Justification = "Cambio probado", RemediationType = "ManualGrant",
                BusinessApplicationId = application.Id, ConnectorId = connector.Id, GovernancePolicyIds = policy.PublicId.ToString()
            };
            db.Add(accessTask);
            sourceId = accessTask.PublicId;
        }
        await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == sourceId);
        var resolution = Assert.IsType<ApprovalResolution>(workflow.Resolution);
        Assert.Null(resolution.BlockReason);
        Assert.Equal(expected, resolution.RequiredDecisions);
        Assert.Equal(3, resolution.Obligations.Count);
        if (accessTask is not null) Assert.Equal(expected, accessTask.RequiredApprovalCount);
        var notice = await db.NotificationOccurrences.SingleAsync(x => x.ApprovalWorkflowId == workflow.PublicId && x.Kind == "ApprovalPending");
        Assert.Equal(new[] { direct.Id, member.Id, responsible.Id }.Order(),
            (await db.UserNotifications.Where(x => x.NotificationOccurrenceId == notice.Id).Select(x => x.RecipientSysUserId).ToArrayAsync()).Order());

        var service = new ApprovalWorkflowService(db);
        foreach (var user in new[] { member, responsible, direct })
        {
            var state = await service.DecisionStateAsync(workflow, user.Id, default);
            Assert.True(state.CanDecide, state.BlockReason);
        }
        var voters = mode == ApprovalDecisionModes.Any ? new[] { member } : new[] { member, responsible, direct };
        foreach (var user in voters)
        {
            var state = await service.DecisionStateAsync(workflow, user.Id, default);
            await service.DecideAsync(sourceType, sourceId, new Approver(user), approve, approve ? "" : "Rechazo de prueba", default,
                workflow.PublicId, 1, Assert.Single(state.ObligationIds), workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion));
            Assert.Equal(!approve ? "Rejected" : user == voters[^1] ? "Approved" : "Pending", workflow.Status);
            await db.SaveChangesAsync();
        }
        var steps = await ApprovalStepsQuery.ReadAsync(db, workflow, default);
        Assert.Equal(approve ? expected : 0, steps.Count(x => x.Status == "Approved"));
        Assert.Equal(approve ? 3 - expected : 0, steps.Count(x => x.Status == "NotRequired"));
        Assert.False((await service.DecisionStateAsync(workflow, direct.Id, default)).CanDecide);
        var states = await NotificationEventStateQuery.ReadAsync(db, [notice], default);
        Assert.Equal(approve ? "Approved" : "Rejected", states[notice.PublicId].Code);
        if (modelTask is not null) Assert.Equal(approve, await ModelChangeApprovalGate.IsSatisfiedAsync(db, modelTask, default));
        if (accessTask is not null) Assert.Equal(approve, await AccessApprovalPolicyValidity.HasContextualAuthorizationAsync(db, accessTask, workflow, default));
    }

    [Theory]
    [InlineData("Leave")]
    [InlineData("Suspended")]
    public async Task NonActiveIdentityCannotDecideOrReceiveNewApprovalNotices(string status)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var person = new Person { EmployeeNumber = "001", FirstName = "Ana", LastName = "Vera", Email = "ana@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var group = new SysGroup { Code = "APROBADORES", Name = "Aprobadores", IsActive = true };
        db.AddRange(person, role, group);
        await db.SaveChangesAsync();
        var user = new SysUser { PersonId = person.Id, Username = "ana", Email = person.Email, IsActive = true };
        db.Add(user);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }, new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id });
        await db.SaveChangesAsync();

        ApprovalWorkflow Workflow(ApprovalLevelDefinition level, ApprovalResolution? resolution = null)
        {
            var proposal = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Paused, EntityType = nameof(OrganizationUnit) };
            db.ExecutionQueueItems.Add(proposal);
            return new() { SourceType = "Model", SourceId = proposal.PublicId, Levels = [level], Resolution = resolution };
        }
        ApprovalWorkflow Direct() => Workflow(new() { UserId = user.PublicId });
        ApprovalWorkflow ByGroup() => Workflow(new() { GroupId = group.PublicId });
        ApprovalWorkflow ByResponsibility() => Workflow(new() { SourceId = "Unit.Responsible" },
            new(false, [new(Guid.NewGuid(), 1, user.PublicId, null, person.PublicId, "Responsable", ["Unit.Responsible:1"])]));

        var workflows = new[] { Direct(), ByGroup(), ByResponsibility() };
        db.AddRange(workflows);
        await db.SaveChangesAsync();
        var workflowService = new ApprovalWorkflowService(db);
        foreach (var workflow in workflows) Assert.True(await workflowService.IsEligibleAsync(workflow, user.Id, default));
        Assert.Equal(3, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == user.Id));

        person.EmploymentStatus = status;
        await db.SaveChangesAsync();
        foreach (var workflow in workflows)
        {
            var decision = await workflowService.DecisionStateAsync(workflow, user.Id, default);
            Assert.False(decision.CanDecide);
            Assert.Contains("Identidad vinculada", decision.BlockReason);
        }

        db.AddRange(Direct(), ByGroup(), ByResponsibility());
        await db.SaveChangesAsync();
        Assert.Equal(3, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == user.Id));
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToListAsync());
    }

    private sealed class Approver(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de responsabilidades";
        public string CorrelationId => "responsabilidades";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "POST";
    }
}

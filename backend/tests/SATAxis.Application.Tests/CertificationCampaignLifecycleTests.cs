using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationCampaignLifecycleTests
{
    [Fact]
    public void CampaignStatusContractKeepsOnlyStatesProducedByTheLifecycle()
    {
        var statusFields = typeof(CertificationCampaignStatuses)
            .GetFields()
            .Select(field => Assert.IsType<string>(field.GetRawConstantValue()))
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[]
        {
            CertificationCampaignStatuses.Cancelled,
            CertificationCampaignStatuses.Completed,
            CertificationCampaignStatuses.Draft,
            CertificationCampaignStatuses.Failed,
            CertificationCampaignStatuses.Paused,
            CertificationCampaignStatuses.PendingVerification,
            CertificationCampaignStatuses.Running,
            CertificationCampaignStatuses.Scheduled
        }.OrderBy(value => value, StringComparer.Ordinal).ToArray(), statusFields);

        using var db = CreateDbContext();
        var campaignEntity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(CertificationCampaign))!;
        var statusProperty = campaignEntity.FindProperty(nameof(CertificationCampaign.Status))!;
        var constraint = Assert.Single(campaignEntity.GetCheckConstraints(),
            value => value.Name == "CK_CertificationCampaign_Status");

        Assert.Equal(32, statusProperty.GetMaxLength());
        Assert.All(statusFields, status => Assert.Contains($"N'{status}'", constraint.Sql, StringComparison.Ordinal));
        Assert.DoesNotContain("Archived", constraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Closing", constraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("NoEvidence", constraint.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void RunHasRequiredNoActionForeignKeyAndHistoricalIndexesAreUnfiltered()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(CertificationCampaignRun))!;
        var campaignForeignKey = Assert.Single(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(CertificationCampaign)
            && foreignKey.Properties.Single().Name == nameof(CertificationCampaignRun.CertificationCampaignId));

        Assert.True(campaignForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, campaignForeignKey.DeleteBehavior);
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(CertificationCampaignRun.CertificationCampaignId),
                nameof(CertificationCampaignRun.StartedAt)
            })
            && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Single().Name == nameof(CertificationCampaignRun.RunNumber)
            && index.IsUnique
            && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Single().Name == nameof(CertificationCampaignRun.RetryOfCertificationCampaignRunId)
            && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Single().Name == nameof(CertificationCampaignRun.VerifiedBySysUserId)
            && string.IsNullOrWhiteSpace(index.GetFilter()));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCampaignDeletionKeepsDraftEventsAndDoesNotStartExecution()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = CreateCampaign("CRT-DRAFT-DELETE");
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        var campaignEvent = new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            Stage = "DraftCreated",
            Level = "Information",
            Message = "Borrador creado.",
            DetailsJson = "{}"
        };
        db.CertificationCampaignEvents.Add(campaignEvent);
        await db.SaveChangesAsync();

        var actor = await ChangeTaskTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var service = CreateService(db, actor, tasks, audit);
        var response = await service.DeleteLocalCampaignAsync(campaign.PublicId, "Retiro del borrador", Guid.NewGuid(), default);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var task = Assert.IsType<AccessChangeTaskDto>(response.Value);
        Assert.Equal("Applied", task.ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.True(await verify.CertificationCampaigns.IgnoreQueryFilters().AnyAsync(x => x.Id == campaign.Id && x.IsDeleted));
        Assert.True(await verify.CertificationCampaignEvents.IgnoreQueryFilters().AnyAsync(x => x.Id == campaignEvent.Id));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedDraftDeleteKeepsCampaignEffectiveUntilWorkerAndPreservesEvents()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = CreateCampaign("CRT-DRAFT-DELETE");
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        var campaignEvent = new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            Stage = "DraftCreated",
            Level = "Information",
            Message = "Borrador creado.",
            DetailsJson = "{}"
        };
        db.CertificationCampaignEvents.Add(campaignEvent);
        await db.SaveChangesAsync();

        var currentUser = new TestCurrentSysUserService();
        var tasks = new AccessChangeTaskApplicationService(db, currentUser);
        var service = CreateService(db, currentUser, tasks, PartialUpdateSqlFixture.Audit(db));

        var requested = await service.DeleteCampaignAsync(campaign.PublicId,
            operationReason: "Retiro del borrador solicitado");

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var stillEffective = await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == campaign.Id);
        Assert.False(stillEffective.IsDeleted);
        Assert.Equal(CertificationCampaignStatuses.Draft, stillEffective.Status);
        var summary = Assert.Single(await service.ListOperationalAsync());
        Assert.True(summary.DeletionPending);
        Assert.False(summary.CanEdit);
        Assert.False(summary.CanDelete);
        Assert.NotNull(summary.DeletionTaskId);
        var summaryOperation = Assert.Single(summary.GovernedOperations);
        Assert.Equal(summary.DeletionTaskId, summaryOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, summaryOperation.OperationType);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateCampaignMutationAsync(campaign.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.CertificationCampaignEntityType);
        Assert.Equal("Retiro del borrador solicitado", OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)?.Reason);
        var workbench = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new CertificationScopeResolver(db, null!),
            new EffectiveAccessCalculationService(db),
            currentUser,
            new NullAuditWriter(),
            new FixedTimeZoneProvider());
        var workbenchResult = await workbench.GetCampaignsAsync(CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, workbenchResult.Status);
        var workbenchRow = Assert.Single(JsonSerializer.SerializeToElement(
            workbenchResult.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().ToArray());
        Assert.True(workbenchRow.GetProperty("deletionPending").GetBoolean());
        Assert.False(workbenchRow.GetProperty("canEdit").GetBoolean());
        Assert.False(workbenchRow.GetProperty("canDelete").GetBoolean());
        var workbenchOperation = Assert.Single(
            workbenchRow.GetProperty("governedOperations").EnumerateArray().ToArray());
        Assert.Equal(task.PublicId, workbenchOperation.GetProperty("taskId").GetGuid());
        Assert.Equal(ExecutionOperationTypes.Delete, workbenchOperation.GetProperty("operationType").GetString());
        var editorResult = await workbench.GetDraftForEditAsync(campaign.PublicId, CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, editorResult.Status);
        var editorPayload = JsonSerializer.SerializeToElement(
            editorResult.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(editorPayload.GetProperty("canEdit").GetBoolean());
        Assert.Equal(
            task.PublicId,
            Assert.Single(editorPayload.GetProperty("governedOperations").EnumerateArray().ToArray())
                .GetProperty("taskId").GetGuid());
        Assert.Equal(
            UseCaseHttpStatus.Conflict,
            (await workbench.GetCampaignForCloneAsync(campaign.PublicId, CancellationToken.None)).Status);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteCampaignByInternalIdAsync(campaign.Id, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteCampaignByInternalIdAsync(campaign.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteCampaignByInternalIdAsync(campaign.Id, task.Id)).Status);
        db.ChangeTracker.Clear();

        var deleted = await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == campaign.Id);
        var preservedEvent = await db.CertificationCampaignEvents.IgnoreQueryFilters().SingleAsync(x => x.Id == campaignEvent.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(CertificationCampaignStatuses.Draft, deleted.Status);
        Assert.False(preservedEvent.IsDeleted);
        Assert.Equal("Borrador creado.", preservedEvent.Message);
        var deletionAudit = await db.AuditLogs.SingleAsync(x => x.Action == "Delete" && x.TargetEntityPublicId == campaign.PublicId);
        Assert.Equal("Retiro del borrador solicitado", deletionAudit.Justification);
        using var reasonContext = JsonDocument.Parse(deletionAudit.OperationReasonContextJson);
        Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
    }

    [Fact]
    public async Task DeleteAllowsHistoryAndBlocksSchedulesAndActiveExecution()
    {
        await using var db = CreateDbContext();
        var scheduled = CreateCampaign("CRT-SCHEDULED");
        scheduled.Status = CertificationCampaignStatuses.Scheduled;
        var executed = CreateCampaign("CRT-EXECUTED");
        var withItem = CreateCampaign("CRT-ITEM");
        var withActiveExecution = CreateCampaign("CRT-QUEUED");
        db.CertificationCampaigns.AddRange(scheduled, executed, withItem, withActiveExecution);
        await db.SaveChangesAsync();
        var executedRun = new CertificationCampaignRun
        {
            CertificationCampaignId = executed.Id,
            RunNumber = "CERT-HISTORY-0001",
            Status = CertificationCampaignRunStatuses.Verified,
            TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow
        };
        var itemRun = new CertificationCampaignRun
        {
            CertificationCampaignId = withItem.Id,
            RunNumber = "CERT-HISTORY-0002",
            Status = CertificationCampaignRunStatuses.Verified,
            TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow
        };
        var activeRun = new CertificationCampaignRun
        {
            CertificationCampaignId = withActiveExecution.Id,
            RunNumber = "CERT-ACTIVE-0001",
            Status = CertificationCampaignRunStatuses.Running,
            TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow
        };
        db.CertificationCampaignRuns.AddRange(executedRun, itemRun, activeRun);
        await db.SaveChangesAsync();
        db.CertificationItems.Add(new CertificationItem
        {
            CertificationCampaignId = withItem.Id,
            CertificationCampaignRunId = itemRun.Id,
            SequenceNumber = 1,
            CanonicalAccessKey = "permission:test",
            AccessCode = "TEST",
            AccessDisplayName = "Permiso de prueba"
        });
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            EntityType = nameof(CertificationCampaign),
            EntityId = withActiveExecution.Id,
            JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var currentUser = await db.CreateAdministratorAsync();
        var tasks = new AccessChangeTaskApplicationService(db, currentUser);
        var service = CreateService(db, currentUser, tasks);

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteCampaignAsync(scheduled.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteCampaignAsync(withActiveExecution.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityType == ModelActionExecutionPolicies.CertificationCampaignEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete)
            .ToListAsync());

        var summaries = await service.ListOperationalAsync();
        Assert.Contains(summaries, summary => summary.Id == executed.PublicId && summary.CanDelete);
        Assert.Contains(summaries, summary => summary.Id == withItem.PublicId && summary.CanDelete);
        Assert.Contains(summaries, summary => summary.Id == withActiveExecution.PublicId
                                             && !summary.CanDelete);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteCampaignAsync(executed.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteCampaignAsync(withItem.PublicId)).Status);

        withActiveExecution.Status = CertificationCampaignStatuses.Running;
        await db.SaveChangesAsync();
        var workbench = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new CertificationScopeResolver(db, null!),
            new EffectiveAccessCalculationService(db),
            currentUser,
            new NullAuditWriter(),
            new FixedTimeZoneProvider(),
            permissions: new ResourcePermissionEvaluator(db, currentUser));
        var workbenchResult = await workbench.GetCampaignsAsync(CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, workbenchResult.Status);
        var workbenchRows = JsonSerializer.SerializeToElement(
            workbenchResult.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().ToArray();
        var activeCampaignRow = Assert.Single(workbenchRows.Where(row =>
            row.GetProperty("id").GetGuid() == withActiveExecution.PublicId));
        Assert.Equal(activeRun.PublicId, activeCampaignRow.GetProperty("activeRunId").GetGuid());
        var scheduledDefinition = await workbench.GetDraftForEditAsync(scheduled.PublicId, CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, scheduledDefinition.Status);
        var definition = JsonSerializer.SerializeToElement(scheduledDefinition.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(definition.GetProperty("canEdit").GetBoolean());
        Assert.Contains("conservan su configuración histórica", definition.GetProperty("editBlockReason").GetString());
    }

    [Fact]
    public async Task WorkbenchExposesActiveProgressForAdditionalRunOfCompletedCampaign()
    {
        await using var db = CreateDbContext();
        var campaign = CreateCampaign("CRT-ADDITIONAL-PROGRESS");
        campaign.Status = CertificationCampaignStatuses.Completed;
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();

        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            RunNumber = "CERT-ADDITIONAL-0001",
            Status = CertificationCampaignRunStatuses.Running,
            TriggerSource = CertificationExecutionSources.ManualAdditional,
            StartedAt = DateTimeOffset.UtcNow
        };
        var queueItem = new ExecutionQueueItem
        {
            EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id,
            JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Running,
            ProgressPercent = 5,
            ProgressMessage = "Resolviendo el alcance de la campaña",
            AvailableAt = DateTimeOffset.UtcNow
        };
        db.AddRange(run, queueItem);
        await db.SaveChangesAsync();

        var currentUser = await db.CreateAdministratorAsync();
        var workbench = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new CertificationScopeResolver(db, null!),
            new EffectiveAccessCalculationService(db),
            currentUser,
            new NullAuditWriter(),
            new FixedTimeZoneProvider(),
            permissions: new ResourcePermissionEvaluator(db, currentUser));

        var result = await workbench.GetCampaignsAsync(CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        var row = Assert.Single(JsonSerializer.SerializeToElement(
            result.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().ToArray());
        Assert.Equal(run.PublicId, row.GetProperty("activeRunId").GetGuid());
        var progress = row.GetProperty("activeRunProgress");
        Assert.Equal(queueItem.PublicId, progress.GetProperty("queueItemId").GetGuid());
        Assert.Equal(5, progress.GetProperty("progressPercent").GetInt32());
    }

    [Fact]
    public async Task OperationalAndWorkbenchListsRequireDeletePermission()
    {
        await using var db = CreateDbContext();
        var company = new Company { Code = "COMP-CERT-MANAGER", Name = "Empresa responsable" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var manager = new Person
        {
            EmployeeNumber = "CERT-MANAGER",
            FirstName = "María",
            LastName = "Responsable",
            Email = "cert.manager@example.test",
            CompanyId = company.Id
        };
        db.Persons.Add(manager);
        await db.SaveChangesAsync();
        var user = new SysUser
        {
            Username = "cert.manager",
            DisplayName = "Responsable de certificación",
            Email = manager.Email,
            PersonId = manager.Id
        };
        db.SysUsers.Add(user);
        var campaign = CreateCampaign("CRT-MANAGER-NO-DELETE");
        campaign.CompanyId = company.Id;
        campaign.OwnerPersonId = manager.Id;
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();

        await db.AssignInitialRoleAsync(user, SysRoleCodes.AreaManager);
        var currentUser = new TestCurrentSysUserService(
            user.PublicId,
            new[] { SysRoleCodes.AreaManager });
        var operational = Assert.Single(await CreateService(
            db,
            currentUser,
            new AccessChangeTaskApplicationService(db, currentUser)).ListOperationalAsync());
        Assert.True(operational.CanManage);
        Assert.True(operational.CanEdit);
        Assert.False(operational.CanDelete);
        Assert.Contains("No tenés permiso para eliminar", operational.DeleteBlockReason, StringComparison.Ordinal);

        var workbench = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new CertificationScopeResolver(db, null!),
            new EffectiveAccessCalculationService(db),
            currentUser,
            new NullAuditWriter(),
            permissions: new ResourcePermissionEvaluator(db, currentUser));
        var workbenchResult = await workbench.GetCampaignsAsync(CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, workbenchResult.Status);
        var workbenchRow = Assert.Single(JsonSerializer.SerializeToElement(
            workbenchResult.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray().ToArray());
        Assert.True(workbenchRow.GetProperty("canEdit").GetBoolean());
        Assert.False(workbenchRow.GetProperty("canDelete").GetBoolean());
        Assert.Contains(
            "No tenés permiso para eliminar",
            workbenchRow.GetProperty("deleteBlockReason").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CampaignDeleteIsConfigurableAndRunHasNoAdministrativeDeleteSurface()
    {
        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);

        var root = FindRepositoryRoot();
        var controller = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers", "CertificationCampaignOperationsController.cs"));
        var contracts = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Certification", "ICertificationCampaignApplicationService.cs"));
        var service = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs"));
        var worker = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs"));
        var hook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "campaigns", "hooks", "useCampaigns.ts"));
        var table = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "campaigns", "components", "CampaignsTable.tsx"));

        Assert.Contains("DeleteCampaignAsync", controller + contracts + service, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteCampaignByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("DeleteRunAsync", controller + contracts + service, StringComparison.Ordinal);
        Assert.DoesNotContain("runs/{runId}/delete", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("deleteRun", hook + table, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Eliminar ejecución", hook + table, StringComparison.OrdinalIgnoreCase);
    }

    private static CertificationCampaign CreateCampaign(string code)
    {
        return new()
        {
            Code = code,
            Name = code,
            Description = "Campaña de prueba",
            Type = "ByManager",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Draft,
            Schedule = "Draft"
        };
    }

    private static CertificationCampaignApplicationService CreateService(
        SataxisDbContext db,
        ICurrentSysUserService currentUser,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter? audit = null
    )
    {
        return new(
            db,
            new CertificationEvaluationEngine(),
            audit ?? new NullAuditWriter(),
            null!,
            null!,
            currentUser,
            tasks: tasks);
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-campaign-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public TestCurrentSysUserService(
            Guid? sysUserPublicId = null,
            IReadOnlyList<string>? roles = null)
        {
            SysUserPublicId = sysUserPublicId;
            Roles = roles ?? new[] { SysRoleCodes.SuperAdministrator };
        }

        public Guid? SysUserPublicId { get; }
        public string Username => "prueba-ciclo-certificaciones";
        public IReadOnlyList<string> Roles { get; }
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "certification-campaign-lifecycle-test";
        public string RequestPath => "/tests/certification-campaign-lifecycle";
        public string HttpMethod => "DELETE";
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeZoneProvider : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(TimeZoneInfo.Utc);

        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(
            CancellationToken cancellationToken = default)
        {
            var utcNow = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor(
                "UTC",
                "UTC",
                "Etc/UTC",
                "+00:00",
                utcNow,
                utcNow.UtcDateTime));
        }
    }
}

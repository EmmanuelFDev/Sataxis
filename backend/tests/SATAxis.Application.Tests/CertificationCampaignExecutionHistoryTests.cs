using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationCampaignExecutionHistoryTests
{
    [Fact]
    public async Task RunDetailKeepsFrozenSelectionSummaryWhenCampaignScopeChanges()
    {
        await using var db = CreateDbContext();
        var campaign = Campaign("CRT-SCOPE-SUMMARY", "Campaña con selección histórica");
        campaign.ScopeJson = "{\"summary\":\"Configuración posterior\"}";
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        var run = Run(campaign.Id, "RUN-SCOPE-SUMMARY", CertificationCampaignRunStatuses.PendingVerification,
            DateTimeOffset.UtcNow);
        run.ScopeSnapshotJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            technicalScopeApplications = new[] { new CertificationHierarchyTechnicalApplication(10, "AD", "Plataforma congelada", 20, "APP", "Aplicación congelada", []) },
            selectionSummary = new CertificationScopeSelectionSummary(
                new[] { "Todas las personas activas" }, new[] { "Plataformas: Windows AD, SQL Server" })
        });
        run.TotalItems = 99;
        db.CertificationCampaignRuns.Add(run);
        await db.SaveChangesAsync();
        var originalSnapshot = run.ScopeSnapshotJson;

        var detail = await (await CreateServiceAsync(db)).GetRunAsync(run.PublicId);

        Assert.NotNull(detail?.ScopeSelectionSummary);
        Assert.Equal(new[] { "Todas las personas activas" }, detail!.ScopeSelectionSummary!.PersonPopulation);
        Assert.Equal(new[] { "Plataformas: Windows AD, SQL Server" }, detail.ScopeSelectionSummary.SystemBoundary);
        Assert.False(detail.ScopeSelectionSummary.UsesCurrentNames);
        Assert.NotNull(detail.Overview);
        Assert.Equal(0, detail.Overview!.TotalAccesses);
        Assert.NotNull(detail.Coverage);
        var coverage = Assert.Single(detail.Coverage!.Platforms);
        Assert.Equal("Plataforma congelada", coverage.Label);
        Assert.Equal(0, coverage.People);
        Assert.Equal(0, coverage.ApplicableAccesses);
        Assert.Equal(99, detail.Run.TotalItems);
        Assert.Equal(originalSnapshot, (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).ScopeSnapshotJson);
        Assert.Equal(99, (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).TotalItems);
    }

    [Fact]
    public async Task LiveRunProjectsOnlyTimelineScopeAndExactQueueProgress()
    {
        await using var db = CreateDbContext();
        var campaign = Campaign("CRT-LIVE-01", "Campaña en ejecución");
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();

        var startedAt = new DateTimeOffset(2026, 10, 3, 15, 0, 0, TimeSpan.Zero);
        var run = Run(campaign.Id, "RUN-LIVE-01", CertificationCampaignRunStatuses.Running, startedAt);
        run.ScopeSnapshotJson = "{\"summary\":\"Alcance activo\"}";
        var queueItem = new ExecutionQueueItem
        {
            QueueName = "Certifications",
            JobType = CertificationCampaignQueueJobTypes.Execute,
            EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id,
            Status = ExecutionQueueStatuses.Running,
            ProgressPercent = 37,
            ProgressCurrent = 3,
            ProgressTotal = 8,
            ProgressMessage = "Evaluando accesos",
            LastProgressAt = startedAt.AddSeconds(30),
            StartedAt = startedAt
        };
        db.AddRange(run, queueItem);
        await db.SaveChangesAsync();
        db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRunId = run.Id,
            OccurredAt = startedAt,
            Stage = "EvaluationStarted",
            Level = "Information",
            Message = "La evaluación comenzó.",
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                executionQueueItemPublicId = queueItem.PublicId
            })
        });
        await db.SaveChangesAsync();

        var result = await (await CreateServiceAsync(db)).GetRunLiveAsync(run.PublicId);

        Assert.NotNull(result);
        Assert.Equal(run.PublicId, result!.Run.Id);
        Assert.Equal(queueItem.PublicId, result.Run.ExecutionQueueItemId);
        Assert.Equal(new[] { "La evaluación comenzó." }, result.Events);
        Assert.Single(result.EventDetails);
        Assert.NotNull(result.CampaignScope);
        Assert.NotNull(result.Progress);
        Assert.Equal(ExecutionQueueStatuses.Running, result.Progress!.Status);
        Assert.False(result.Progress.IsTerminal);
        Assert.Equal(37, result.Progress.ProgressPercent);
        Assert.Equal(3, result.Progress.ProgressCurrent);
        Assert.Equal(8, result.Progress.ProgressTotal);
        Assert.Equal("Evaluando accesos", result.Progress.ProgressMessage);
        Assert.Equal(queueItem.LastProgressAt, result.Progress.LastProgressAt);
    }

    [Theory]
    [InlineData(CertificationCampaignRunStatuses.Verified, ExecutionQueueStatuses.Completed, 100, 5, 5)]
    [InlineData(CertificationCampaignRunStatuses.PendingVerification, ExecutionQueueStatuses.Running, 99, 5, 5)]
    [InlineData(CertificationCampaignRunStatuses.PendingVerification, ExecutionQueueStatuses.Paused, 96, 2, 5)]
    [InlineData(CertificationCampaignRunStatuses.Failed, ExecutionQueueStatuses.Failed, 65, 5, 10)]
    [InlineData(CertificationCampaignRunStatuses.Cancelled, ExecutionQueueStatuses.Cancelled, 40, 0, 10)]
    public async Task ExecutionListPreservesProgressForActivePublishedAndStoppedRuns(
        string runStatus, string queueStatus, int percent, long current, long total)
    {
        await using var db = CreateDbContext();
        var campaign = Campaign("CRT-LIST-PROGRESS", "Campaña con progreso");
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();

        var now = new DateTimeOffset(2026, 10, 5, 15, 0, 0, TimeSpan.Zero);
        var activeRun = Run(campaign.Id, "RUN-ACTIVE", CertificationCampaignRunStatuses.Running, now);
        var historicalRun = Run(campaign.Id, "RUN-HISTORY", runStatus, now.AddMinutes(-10));
        var activeQueueItem = new ExecutionQueueItem
        {
            QueueName = "Certifications",
            JobType = CertificationCampaignQueueJobTypes.Execute,
            EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id,
            Status = ExecutionQueueStatuses.Running,
            ProgressPercent = 48,
            ProgressCurrent = 12,
            ProgressTotal = 25,
            ProgressMessage = "Evaluando accesos",
            StartedAt = now
        };
        var historicalQueueItem = new ExecutionQueueItem
        {
            QueueName = "Certifications",
            JobType = CertificationCampaignQueueJobTypes.Execute,
            EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id,
            Status = queueStatus,
            ProgressPercent = percent,
            ProgressCurrent = current,
            ProgressTotal = total,
            ProgressMessage = "Progreso conservado",
            StartedAt = now.AddMinutes(-10),
            FinishedAt = queueStatus is ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Paused
                ? null : now.AddMinutes(-9)
        };
        db.AddRange(activeRun, historicalRun, activeQueueItem, historicalQueueItem);
        await db.SaveChangesAsync();
        db.CertificationCampaignEvents.AddRange(
            new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = activeRun.Id,
                OccurredAt = now,
                Stage = "EvaluationStarted",
                Level = "Information",
                Message = "La evaluación comenzó.",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { executionQueueItemPublicId = activeQueueItem.PublicId })
            },
            new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = historicalRun.Id,
                OccurredAt = now.AddMinutes(-10),
                Stage = "EvaluationStarted",
                Level = "Information",
                Message = "La evaluación comenzó.",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { executionQueueItemPublicId = historicalQueueItem.PublicId })
            });
        await db.SaveChangesAsync();

        var result = await (await CreateServiceAsync(db)).ListRunsAsync(now.AddHours(-1), now.AddHours(1));
        var active = result.Items.Single(item => item.RunNumber == activeRun.RunNumber);
        var historical = result.Items.Single(item => item.RunNumber == historicalRun.RunNumber);
        Assert.Equal(activeQueueItem.PublicId, active.ExecutionQueueItemId);
        Assert.NotNull(active.Progress);
        Assert.Equal(48, active.Progress!.ProgressPercent);
        Assert.Equal(historicalQueueItem.PublicId, historical.ExecutionQueueItemId);
        Assert.NotNull(historical.Progress);
        Assert.Equal(queueStatus, historical.Progress!.Status);
        Assert.Equal(queueStatus is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled,
            historical.Progress.IsTerminal);
        Assert.Equal(percent, historical.Progress.ProgressPercent);
        Assert.Equal(current, historical.Progress.ProgressCurrent);
        Assert.Equal(total, historical.Progress.ProgressTotal);
        Assert.Equal("Progreso conservado", historical.Progress.ProgressMessage);
    }

    [Fact]
    public async Task ModernTechnicalBoundaryDoesNotExpandEvidenceWithOutOfScopeEffectiveAccesses()
    {
        await using var db = CreateDbContext();
        var expectedConnectorPublicId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        // Este caso comprueba el alcance lógico; la traducción SQL se valida en CertificationScopedCaptureSqlTests.
        var platform = new TechnicalPlatform { Code = "AD", Name = "Windows AD", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-AD", Name = "Aplicación AD", Status = "Active" };
        var owner = new Person
        {
            EmployeeNumber = "CERT-OWNER",
            FirstName = "Ana",
            LastName = "Acosta",
            Email = "ana.acosta@nova.com.ar",
            EmploymentStatus = "Active"
        };
        db.AddRange(platform, application, owner);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "TECH-AD-NOVA",
            Name = "Acceso Windows AD Nova.com.ar",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            Status = "Active",
            TechnicalPlatformId = platform.Id
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            PublicId = expectedConnectorPublicId,
            Code = "AD_NOVA",
            Name = "Windows AD Nova.com.ar",
            Status = "Active",
            TechnicalConnectionId = connection.Id
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var link = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        db.BusinessApplicationConnectors.Add(link);
        await db.SaveChangesAsync();
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(
                false,
                new[]
                {
                    new CertificationOrganizationalDimension(
                        CertificationOrganizationalDimensionTypes.Position,
                        new[] { Guid.Parse("22222222-3333-4444-5555-666666666666") })
                }),
            new CertificationTechnicalSelection(
                false,
                new[]
                {
                    new CertificationTechnicalDimension(
                        CertificationTechnicalDimensionTypes.TechnicalPlatform,
                        new[] { platform.PublicId })
                }));
        var resolved = new CertificationResolvedDefinitionScope(
            definition,
            new long[] { owner.Id },
            new long[] { 2 },
            new long[] { platform.Id },
            new long[] { application.Id },
            Array.Empty<long>(),
            new long[] { 12 },
            new long[] { connector.Id },
            "Alcance AD");
        var service = new CertificationCampaignApplicationService(
            db,
            new CertificationEvaluationEngine(),
            null!,
            null!,
            null!,
            new TestCurrentSysUserService(),
            new OutOfScopeEffectiveAccessService(),
            new FixedDefinitionScopeResolver(resolved));
        var scopeJson = System.Text.Json.JsonSerializer.Serialize(new { scopeDefinition = definition });
        var campaign = Campaign("CRT-QUEUE-PLAN", "Campaña con bloqueo por conector");
        campaign.OwnerPersonId = owner.Id;
        campaign.ScopeJson = scopeJson;
        db.SysUsers.Add(new SysUser
        {
            Username = "certification-owner",
            DisplayName = owner.FullName,
            Email = owner.Email,
            PersonId = owner.Id,
            IsActive = true
        });
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var method = typeof(CertificationCampaignApplicationService).GetMethod(
            "ResolveExecutionScopeAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(method);
        var invocation = Assert.IsAssignableFrom<Task>(method!.Invoke(service, new object[] { scopeJson, CancellationToken.None, false }));
        await invocation;
        var result = invocation.GetType().GetProperty("Result")!.GetValue(invocation)!;
        var evidenceScope = Assert.IsType<CertificationScope>(result.GetType().GetProperty("EvidenceScope")!.GetValue(result));
        var evidenceConnectorIds = Assert.IsAssignableFrom<IReadOnlySet<Guid>>(
            result.GetType().GetProperty("EvidenceConnectorIds")!.GetValue(result));
        var snapshotJson = Assert.IsType<string>(result.GetType().GetProperty("SnapshotJson")!.GetValue(result));

        Assert.Equal(new long[] { platform.Id }, evidenceScope.TechnicalPlatformIds.OrderBy(x => x));
        Assert.Equal(new long[] { application.Id }, evidenceScope.BusinessApplicationIds.OrderBy(x => x));
        Assert.Equal(new[] { expectedConnectorPublicId }, evidenceConnectorIds.OrderBy(x => x));
        Assert.DoesNotContain(20, evidenceScope.TechnicalPlatformIds);
        Assert.DoesNotContain(21, evidenceScope.BusinessApplicationIds);
        Assert.Contains($"\"evidenceTechnicalPlatformIds\":[{platform.Id}]", snapshotJson, StringComparison.Ordinal);
        Assert.Contains($"\"evidenceBusinessApplicationIds\":[{application.Id}]", snapshotJson, StringComparison.Ordinal);
        Assert.Contains($"\"evidenceConnectorIds\":[\"{expectedConnectorPublicId:D}\"]", snapshotJson, StringComparison.OrdinalIgnoreCase);
        var selectionSummary = await CertificationScopeSelectionSummaryBuilder.ReadAsync(snapshotJson, null);
        Assert.NotNull(selectionSummary);
        Assert.Single(selectionSummary.PersonPopulation);
        Assert.Single(selectionSummary.SystemBoundary);
        Assert.False(selectionSummary.UsesCurrentNames);

        var queuePlan = await service.GetExecutionQueuePlanAsync(campaign.PublicId);
        var queueConnector = Assert.Single(queuePlan.Connectors);
        Assert.Equal(campaign.Id, queuePlan.CampaignId);
        Assert.Equal(connector.Id, queueConnector.ConnectorId);
        Assert.Equal(expectedConnectorPublicId, queueConnector.ConnectorPublicId);

        // Compartir Plataforma no habilita el Conector si la Aplicación ya no lo tiene asociado.
        db.BusinessApplicationConnectors.Remove(await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == link.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Empty((await service.GetExecutionQueuePlanAsync(campaign.PublicId)).Connectors);
    }

    [Fact]
    public async Task RangePagesEveryExecutionWhileCurrentDeviationsUseLatestUsableRunPerCampaign()
    {
        await using var db = CreateDbContext();
        var now = new DateTimeOffset(2026, 8, 22, 15, 0, 0, TimeSpan.Zero);
        var firstCampaign = Campaign("CRT-RANGE-01", "Campaña repetida");
        firstCampaign.ScopeJson = System.Text.Json.JsonSerializer.Serialize(new { startAt = "2026-09-01T09:00" });
        var secondCampaign = Campaign("CRT-RANGE-02", "Campaña sin evidencia");
        var thirdCampaign = Campaign("CRT-RANGE-03", "Campaña ejecutándose");
        var fourthCampaign = Campaign("CRT-RANGE-04", "Campaña vigente fuera del rango");
        db.CertificationCampaigns.AddRange(firstCampaign, secondCampaign, thirdCampaign, fourthCampaign);
        await db.SaveChangesAsync();

        var partialRun = Run(firstCampaign.Id, "RUN-PARTIAL", CertificationCampaignRunStatuses.PendingVerification, now.AddDays(-3), missing: 4);
        var outsideRangeRun = Run(fourthCampaign.Id, "RUN-CURRENT-OUTSIDE-RANGE", CertificationCampaignRunStatuses.Verified, now.AddDays(-60), missing: 3);
        db.CertificationCampaignRuns.AddRange(
            Run(firstCampaign.Id, "RUN-OLD", CertificationCampaignRunStatuses.Verified, now.AddDays(-40), missing: 10),
            partialRun,
            Run(firstCampaign.Id, "RUN-FAILED", CertificationCampaignRunStatuses.Failed, now.AddDays(-2)),
            Run(secondCampaign.Id, "RUN-NO-EVIDENCE", CertificationCampaignRunStatuses.PendingVerification, now.AddDays(-1)),
            Run(thirdCampaign.Id, "RUN-RUNNING", CertificationCampaignRunStatuses.Running, now),
            outsideRangeRun);
        await db.SaveChangesAsync();
        var periodFindings = FindingItems(firstCampaign.Id, partialRun.Id, 4).ToArray();
        periodFindings[0].Criticality = "Critical";
        periodFindings[1].Criticality = "High";
        var outsideRangeFindings = FindingItems(fourthCampaign.Id, outsideRangeRun.Id, 3).ToArray();
        outsideRangeFindings[0].Criticality = "Critical";
        db.CertificationItems.AddRange(periodFindings.Concat(outsideRangeFindings));
        await db.SaveChangesAsync();

        var service = await CreateServiceAsync(db);
        var result = await service.ListRunsAsync(now.AddDays(-7), now.AddDays(1), page: 1, pageSize: 2);

        Assert.Equal(4, result.TotalCount);
        Assert.Equal(0, result.VerifiedCount);
        Assert.Equal(2, result.TotalPages);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(1, result.RunningCount);
        Assert.Equal(7, result.CurrentDeviationCount);
        Assert.Equal(4, result.PeriodDeviationCount);
        Assert.Equal(2, result.PeriodHighRiskDeviationCount);
        Assert.Equal(1, result.CampaignsWithoutCurrentResultCount);
        Assert.DoesNotContain(result.Items, run => run.RunNumber == "RUN-OLD");

        var secondPage = await service.ListRunsAsync(now.AddDays(-7), now.AddDays(1), page: 2, pageSize: 2);
        Assert.Equal(2, secondPage.Items.Count);
        Assert.Equal(4, secondPage.TotalCount);
        Assert.Equal(0, secondPage.VerifiedCount);
        Assert.Equal(4, secondPage.Items.Single(run => run.RunNumber == "RUN-PARTIAL").DeviationCount);

        var broadRange = await service.ListRunsAsync(now.AddDays(-70), now.AddDays(1), page: 1, pageSize: 2);
        Assert.Equal(6, broadRange.TotalCount);
        Assert.Equal(2, broadRange.VerifiedCount);
        var searched = await service.ListRunsAsync(now.AddDays(-70), now.AddDays(1), search: "RUN-OLD");
        Assert.Equal(1, searched.TotalCount);
        Assert.Equal(1, searched.VerifiedCount);
        var failed = await service.ListRunsAsync(now.AddDays(-70), now.AddDays(1), status: "failed");
        Assert.Equal(1, failed.TotalCount);
        Assert.Equal(0, failed.VerifiedCount);

        var campaigns = await service.ListOperationalAsync();
        var firstSummary = campaigns.Single(row => row.Code == firstCampaign.Code);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, firstSummary.LastRunStatus);
        Assert.Equal(partialRun.PublicId, firstSummary.CurrentResultRunId);
        Assert.Equal("RUN-PARTIAL", firstSummary.CurrentResultRunNumber);
        Assert.Equal(partialRun.StartedAt, firstSummary.CurrentResultStartedAt);
        Assert.Equal(4, firstSummary.CurrentDeviationCount);
        Assert.Equal(0, firstSummary.LastRunDeviationCount);
        Assert.Equal("2026-09-01T09:00", firstSummary.ConfiguredStartAt);
        Assert.NotNull(campaigns.Single(row => row.Code == secondCampaign.Code).CurrentResultRunId);
    }

    [Fact]
    public async Task LatestRunForCampaignReturnsOnlyTheNewestRunAfterTheRequestedInstant()
    {
        await using var db = CreateDbContext();
        var now = new DateTimeOffset(2026, 10, 1, 15, 0, 0, TimeSpan.Zero);
        var targetCampaign = Campaign("CRT-LATEST-TARGET", "Campaña objetivo");
        var otherCampaign = Campaign("CRT-LATEST-OTHER", "Otra campaña");
        db.CertificationCampaigns.AddRange(targetCampaign, otherCampaign);
        await db.SaveChangesAsync();

        var expected = Run(
            targetCampaign.Id,
            "RUN-LATEST",
            CertificationCampaignRunStatuses.Running,
            now);
        db.CertificationCampaignRuns.AddRange(
            Run(targetCampaign.Id, "RUN-OLD", CertificationCampaignRunStatuses.Verified, now.AddHours(-2)),
            expected,
            Run(otherCampaign.Id, "RUN-OTHER", CertificationCampaignRunStatuses.Running, now.AddMinutes(1)));
        await db.SaveChangesAsync();

        var service = await CreateServiceAsync(db);
        var result = await service.GetLatestRunForCampaignAsync(
            targetCampaign.PublicId,
            now.AddMinutes(-1));
        var missing = await service.GetLatestRunForCampaignAsync(
            targetCampaign.PublicId,
            now.AddMinutes(1));

        Assert.NotNull(result);
        Assert.Equal(expected.PublicId, result!.Id);
        Assert.Equal(targetCampaign.PublicId, result.CampaignId);
        Assert.Null(missing);
    }

    [Fact]
    public async Task PaginationDoesNotApplyAnImplicitOneHundredFiftyExecutionLimit()
    {
        await using var db = CreateDbContext();
        var now = new DateTimeOffset(2026, 8, 22, 15, 0, 0, TimeSpan.Zero);
        var campaign = Campaign("CRT-RANGE-MANY", "Campaña con historial extenso");
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        db.CertificationCampaignRuns.AddRange(Enumerable.Range(1, 160)
            .Select(index => Run(
                campaign.Id,
                $"RUN-{index:000}",
                CertificationCampaignRunStatuses.Verified,
                now.AddMinutes(-index))));
        await db.SaveChangesAsync();

        var service = await CreateServiceAsync(db);
        var firstPage = await service.ListRunsAsync(now.AddDays(-1), now.AddDays(1), page: 1, pageSize: 100);
        var secondPage = await service.ListRunsAsync(now.AddDays(-1), now.AddDays(1), page: 2, pageSize: 100);

        Assert.Equal(160, firstPage.TotalCount);
        Assert.Equal(2, firstPage.TotalPages);
        Assert.Equal(100, firstPage.Items.Count);
        Assert.Equal(60, secondPage.Items.Count);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RunDetailAndIndicatorsRemainFrozenAfterCurrentOrganizationAndTechnicalDataChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var capturedAt = new DateTimeOffset(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);
        var campaign = Campaign("CRT-HISTORICAL-DETAIL", "Campaña histórica");
        var person = new Person
        {
            EmployeeNumber = "ACT-001",
            FirstName = "Ana",
            LastName = "Actual",
            Email = "ana.actual@nova.com.ar"
        };
        var technicalPlatform = new TechnicalPlatform
        {
            Code = "AD-ACTUAL",
            Name = "Active Directory actual"
        };
        var application = new BusinessApplication
        {
            Code = "APP-ACTUAL",
            Name = "Aplicación actual"
        };
        var unitType = new OrganizationUnitType { Code = "HIST-UNIT", Name = "Unidad histórica" };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();
        var organizationUnit = new OrganizationUnit
        {
            Code = "SUC-ACTUAL",
            Name = "Sucursal actual",
            OrganizationUnitTypeId = unitType.Id
        };
        var position = new Position
        {
            Code = "POS-ACTUAL",
            Name = "Cajero actual"
        };
        var laborRole = new LaborRole
        {
            Code = "ROL-ACTUAL",
            Name = "Rol laboral actual"
        };
        db.AddRange(campaign, person, technicalPlatform, application, organizationUnit, position, laborRole);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "HIST-CONN", Name = "Conexión histórica", TechnicalPlatformId = technicalPlatform.Id };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "HIST-CONNECTOR", Name = "Conector histórico", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "HIST-RESOURCE", TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.Function,
            ExternalReference = "historical-permission" };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        var technicalPermission = new TechnicalPermission
        {
            Code = "PERM-ACTUAL",
            Name = "Permiso actual",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Action = "Read"
        };
        db.TechnicalPermissions.Add(technicalPermission);
        await db.SaveChangesAsync();

        var run = Run(campaign.Id, "RUN-HISTORICAL-DETAIL", CertificationCampaignRunStatuses.Verified, capturedAt);
        run.TotalItems = 1;
        run.EvaluatedCount = 1;
        run.CompliantCount = 1;
        run.EvidenceSourcesJson = "[]";
        run.ScopeSnapshotJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            personContextsCapturedAt = capturedAt,
            personContexts = new[]
            {
                new CertificationPersonContextSnapshot(
                    person.Id,
                    person.PublicId,
                    null,
                    "Ana Histórica",
                    "HIST-001",
                    capturedAt,
                    new[]
                    {
                        new CertificationFormalAssignmentContext(
                            101,
                            true,
                            position.Id,
                            "POS-HIST",
                            "Cajero histórico",
                            new[]
                            {
                                new CertificationOrganizationUnitSegment(organizationUnit.Id, "SUC-HIST", "Sucursal histórica")
                            })
                    },
                    new[]
                    {
                        new CertificationLaborRoleContext(
                            laborRole.Id,
                            "ROL-HIST",
                            "Rol laboral histórico",
                            new[]
                            {
                                new CertificationLaborRoleOrigin(
                                    CertificationLaborRoleOriginTypes.Position,
                                    position.Id,
                                    "Cajero histórico")
                            })
                    },
                    Array.Empty<CertificationAgileRoleContext>())
            },
            technicalScopeApplications = new[]
            {
                new CertificationHierarchyTechnicalApplication(
                    technicalPlatform.Id,
                    "AD-HIST",
                    "Active Directory histórico",
                    application.Id,
                    "APP-HIST",
                    "Aplicación histórica",
                    Array.Empty<Guid>())
            }
        });
        db.CertificationCampaignRuns.Add(run);
        await db.SaveChangesAsync();
        db.CertificationItems.Add(new CertificationItem
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRunId = run.Id,
            SequenceNumber = 1,
            PersonId = person.Id,
            TechnicalPlatformId = technicalPlatform.Id,
            BusinessApplicationId = application.Id,
            TechnicalPermissionId = technicalPermission.Id,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            CanonicalAccessKey = "HIST|PERMISSION|1",
            AccessCode = "PERM-HIST",
            AccessDisplayName = "Permiso histórico",
            AccessComparisonResult = CertificationAccessComparisonResults.Compliant
        });
        await db.SaveChangesAsync();

        var service = await CreateServiceAsync(db);
        var detailBefore = await service.GetRunAsync(run.PublicId);
        var peopleBefore = await service.GetPersonResultsAsync(run.PublicId, new CertificationPersonResultQuery(PageSize: 100));
        var hierarchyBefore = await service.GetHierarchyAsync(run.PublicId, new CertificationHierarchyQuery(PageSize: 100));
        var indicatorsBefore = await service.ListRunsAsync(capturedAt.AddDays(-1), capturedAt.AddDays(1), page: 1, pageSize: 100);

        person.EmployeeNumber = "ACT-CHANGED";
        person.FirstName = "Persona";
        person.LastName = "Modificada";
        person.Email = "persona.modificada@nova.com.ar";
        organizationUnit.Code = "SUC-CHANGED";
        organizationUnit.Name = "Sucursal modificada";
        position.Code = "POS-CHANGED";
        position.Name = "Posición modificada";
        laborRole.Code = "ROL-CHANGED";
        laborRole.Name = "Rol laboral modificado";
        technicalPlatform.Code = "PLATFORM-CHANGED";
        technicalPlatform.Name = "Plataforma modificada";
        application.Code = "APP-CHANGED";
        application.Name = "Aplicación modificada";
        technicalPermission.Code = "PERM-CHANGED";
        technicalPermission.Name = "Permiso modificado";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var detailAfter = await service.GetRunAsync(run.PublicId);
        var peopleAfter = await service.GetPersonResultsAsync(run.PublicId, new CertificationPersonResultQuery(PageSize: 100));
        var hierarchyAfter = await service.GetHierarchyAsync(run.PublicId, new CertificationHierarchyQuery(PageSize: 100));
        var indicatorsAfter = await service.ListRunsAsync(capturedAt.AddDays(-1), capturedAt.AddDays(1), page: 1, pageSize: 100);

        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(detailBefore),
            System.Text.Json.JsonSerializer.Serialize(detailAfter));
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(peopleBefore),
            System.Text.Json.JsonSerializer.Serialize(peopleAfter));
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(hierarchyBefore),
            System.Text.Json.JsonSerializer.Serialize(hierarchyAfter));
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(indicatorsBefore),
            System.Text.Json.JsonSerializer.Serialize(indicatorsAfter));

        Assert.NotNull(detailAfter);
        var evaluation = Assert.Single(detailAfter!.Evaluations);
        Assert.Equal("Ana Histórica", evaluation.PersonName);
        Assert.Equal("HIST-001", evaluation.EmployeeNumber);
        Assert.Equal("Sucursal histórica", evaluation.OrganizationUnitName);
        Assert.Equal("Active Directory histórico", evaluation.TechnicalPlatformName);
        Assert.Equal("Aplicación histórica", evaluation.ApplicationName);
        Assert.Equal(1, detailAfter.Run.TotalItems);
        Assert.Equal(0, detailAfter.Run.DeviationCount);
    }

    private static async Task<CertificationCampaignApplicationService> CreateServiceAsync(SataxisDbContext db)
    {
        return new(
            db,
            new CertificationEvaluationEngine(),
            null!,
            null!,
            null!,
            await db.CreateAdministratorAsync());
    }

    private static CertificationCampaign Campaign(
        string code,
        string name
    )
    {
        return new()
        {
            Code = code,
            Name = name,
            Status = CertificationCampaignStatuses.Completed
        };
    }

    private static CertificationCampaignRun Run(
        long campaignId,
        string number,
        string status,
        DateTimeOffset startedAt,
        int missing = 0
    )
    {
        return new()
        {
            CertificationCampaignId = campaignId,
            RunNumber = number,
            Status = status,
            StartedAt = startedAt,
            FinishedAt = status == CertificationCampaignRunStatuses.Running ? null : startedAt.AddMinutes(5),
            TotalItems = missing,
            EvaluatedCount = missing,
            MissingCount = missing
        };
    }

    private static IEnumerable<CertificationItem> FindingItems(
        long campaignId,
        long runId,
        int count
    )
    {
        return Enumerable.Range(1, count).Select(sequence => new CertificationItem
        {
            CertificationCampaignId = campaignId,
            CertificationCampaignRunId = runId,
            SequenceNumber = sequence,
            CanonicalAccessKey = $"TEST|{runId}|{sequence}",
            AccessCode = $"TEST-{sequence}",
            AccessDisplayName = $"Acceso de prueba {sequence}",
            AccessComparisonResult = sequence == count
                ? CertificationAccessComparisonResults.Unmapped
                : CertificationAccessComparisonResults.Missing
        });
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-campaign-execution-history-{Guid.NewGuid():N}")
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "certification-history-test";
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "SATAxisTest";
        public string CorrelationId => "certification-history";
        public string RequestPath => "/api/certificationcampaigns/executions";
        public string HttpMethod => "GET";
    }

    private sealed class OutOfScopeEffectiveAccessService : IEffectiveAccessCalculationService
    {
        public Task<EffectiveAccessCalculation?> CalculateAsync(
            long personId,
            DateTimeOffset effectiveAt,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<EffectiveAccessCalculation?>(new EffectiveAccessCalculation(
                personId,
                effectiveAt,
                true,
                Array.Empty<EffectiveTechnicalAccess>(),
                new[]
                {
                    new EffectiveTechnicalAccess(
                        CertificationAccessKinds.TechnicalPermission,
                        22,
                        Guid.NewGuid(),
                        "SQL-PERM",
                        "Permiso SQL fuera del alcance",
                        20,
                        "SQL Server",
                        21,
                        "Aplicación SQL",
                        true,
                        false,
                        EffectiveAccessClassifications.Missing,
                        Array.Empty<EffectiveAccessOrigin>(),
                        Array.Empty<EffectiveAccessOrigin>())
                }));
        }
    }

    private sealed class FixedDefinitionScopeResolver(CertificationResolvedDefinitionScope resolved) : ICertificationScopeResolver
    {
        public Task<PagedResult<EnterpriseLookupItem>> SearchOptionsAsync(
            CertificationScopeOptionsRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<EnterpriseLookupItem>> GetOptionsByIdsAsync(
            string type,
            IReadOnlyList<Guid>? ids,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<EnterpriseLookupItem>>(Array.Empty<EnterpriseLookupItem>());
        }

        public Task<CertificationResolvedScope> ResolveAsync(
            IReadOnlyList<CertificationScopeDimension>? dimensions,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<CertificationResolvedDefinitionScope> ResolveDefinitionAsync(
            CertificationScopeDefinition definition,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(resolved);
        }
    }
}

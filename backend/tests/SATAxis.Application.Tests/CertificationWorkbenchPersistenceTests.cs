using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Lookups;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationWorkbenchPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogPropagatesSourceErrorsAndCancellation(bool cancelled)
    {
        await using var db = CreateDatabase();
        Exception failure = cancelled
            ? new OperationCanceledException("Se canceló la lectura del catálogo.")
            : new InvalidOperationException("No se pudo leer el catálogo ágil.");
        var user = new TestCurrentSysUserService();
        var service = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db), new FailingAgileStore(failure), new ExecutionQueueService(db, user),
            new EmptyCertificationScopeResolver(), new EffectiveAccessCalculationService(db), user, new RecordingAuditWriter());

        var reported = await Assert.ThrowsAsync(failure.GetType(), () => service.GetCatalogAsync(CancellationToken.None));
        Assert.Same(failure, reported);
    }

    [Fact]
    public async Task CampaignAndInitialEventPersistInTheSameUnitOfWork()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-TEST-0001",
            Name = "Certificación Cajero",
            Description = "Prueba de persistencia",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Draft
        };
        var campaignEvent = new CertificationCampaignEvent
        {
            CertificationCampaign = campaign,
            Stage = "Draft",
            Message = "Campaña creada."
        };

        db.AddRange(campaign, campaignEvent);
        await db.SaveChangesAsync();

        Assert.True(campaign.Id > 0);
        Assert.Equal(campaign.Id, campaignEvent.CertificationCampaignId);
        Assert.Equal(campaign.Id, await db.CertificationCampaignEvents
            .Select(x => x.CertificationCampaignId)
            .SingleAsync());
    }

    [Fact]
    public async Task DraftUpdatePreservesCampaignIdentityAndAddsAuditEvent()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-TEST-0002",
            Name = "Certificación Cajero",
            Description = "Configuración inicial",
            ScopeJson = "{\"dimensions\":[{\"type\":\"Position\",\"ids\":[1]}]}",
            Status = CertificationCampaignStatuses.Draft
        };
        db.Add(campaign);
        await db.SaveChangesAsync();
        var originalId = campaign.Id;

        campaign.Name = "Certificación Cajero actualizada";
        campaign.ScopeJson = "{\"dimensions\":[{\"type\":\"Position\",\"ids\":[2]}]}";
        campaign.UpdatedAt = DateTimeOffset.UtcNow;
        db.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            Stage = "DraftUpdated",
            Message = "Borrador actualizado sin ejecución ni programación."
        });
        await db.SaveChangesAsync();

        Assert.Equal(originalId, campaign.Id);
        Assert.Equal("Certificación Cajero actualizada", await db.CertificationCampaigns.Select(x => x.Name).SingleAsync());
        Assert.Equal("DraftUpdated", await db.CertificationCampaignEvents.Select(x => x.Stage).SingleAsync());
    }

    [Fact]
    public async Task DraftPersistsItsResponsiblePerson()
    {
        await using var db = CreateDatabase();
        var person = new Person
        {
            EmployeeNumber = "RESP-CRT-001",
            FirstName = "Responsable",
            LastName = "Certificación",
            Email = "responsable.certificacion@nova.com.ar"
        };
        db.Add(person);
        await db.SaveChangesAsync();

        db.Add(new CertificationCampaign
        {
            Code = "CRT-TEST-OWNER",
            Name = "Certificación con responsable",
            Description = "Prueba de responsable",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Draft,
            OwnerPersonId = person.Id
        });
        await db.SaveChangesAsync();

        Assert.Equal(person.Id, await db.CertificationCampaigns.Select(x => x.OwnerPersonId).SingleAsync());
    }

    [Fact]
    public async Task DraftDoesNotPersistRemovedPerItemGovernanceFields()
    {
        await using var db = CreateDatabase();
        db.Add(new CertificationCampaign
        {
            Code = "CRT-TEST-GOVERNANCE",
            Name = "Certificación con criterio de cierre",
            Description = "Prueba de criterio de cierre",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Draft
        });
        await db.SaveChangesAsync();

        _ = await db.CertificationCampaigns.SingleAsync();
        var entityType = db.Model.FindEntityType(typeof(CertificationCampaign));
        Assert.NotNull(entityType);
        Assert.Null(entityType.FindProperty("ClosureCriteriaJson"));
        Assert.Null(entityType.FindProperty("DueDate"));
        Assert.Null(entityType.FindProperty("Frequency"));
        Assert.Null(entityType.FindProperty("ReminderPolicyJson"));
        Assert.Null(entityType.FindProperty("EscalationPolicyJson"));
    }

    [Fact]
    public async Task ClonedDraftPreservesItsCompanyAndVersionLineage()
    {
        await using var db = CreateDatabase();
        var company = new Company { Code = "COMP-CRT", Name = "Empresa certificadora" };
        db.Add(company);
        await db.SaveChangesAsync();
        var source = new CertificationCampaign
        {
            Code = "CRT-TEST-SOURCE",
            Name = "Campaña de origen",
            Description = "Historia inmutable",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Completed,
            CompanyId = company.Id,
            VersionNumber = 1
        };
        db.Add(source);
        await db.SaveChangesAsync();
        db.Add(new CertificationCampaign
        {
            Code = "CRT-TEST-CLONE",
            Name = "Nueva versión",
            Description = "Borrador enlazado",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Draft,
            CompanyId = company.Id,
            SourceCertificationCampaignId = source.Id,
            VersionNumber = 2
        });
        await db.SaveChangesAsync();

        var clone = await db.CertificationCampaigns.SingleAsync(x => x.Code == "CRT-TEST-CLONE");
        Assert.Equal(company.Id, clone.CompanyId);
        Assert.Equal(source.Id, clone.SourceCertificationCampaignId);
        Assert.Equal(2, clone.VersionNumber);
        Assert.Equal(CertificationCampaignStatuses.Completed, await db.CertificationCampaigns.Where(x => x.Id == source.Id).Select(x => x.Status).SingleAsync());
    }

    [Fact]
    public async Task RepeatedCloneRequestReturnsOneVersionWithoutQueueOrDuplicateAudit()
    {
        await using var db = CreateDatabase();
        var company = new Company { Code = "COMP-IDEMP", Name = "Empresa idempotente" };
        db.Add(company);
        await db.SaveChangesAsync();
        var person = new Person
        {
            EmployeeNumber = "EMP-IDEMP",
            FirstName = "Ana",
            LastName = "Acosta",
            Email = "ana.acosta@example.test",
            CompanyId = company.Id
        };
        db.Add(person);
        await db.SaveChangesAsync();
        db.Add(new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = 1,
            Username = "ana.acosta",
            NormalizedUsername = "ANA.ACOSTA"
        });
        var source = new CertificationCampaign
        {
            Code = "CRT-IDEMP-SOURCE",
            Name = "Campaña de origen idempotente",
            Description = "Historia inmutable",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Completed,
            CompanyId = company.Id,
            OwnerPersonId = person.Id,
            VersionNumber = 1
        };
        db.Add(source);
        await db.SaveChangesAsync();

        var requestId = Guid.NewGuid();
        var payload = JsonSerializer.SerializeToElement(new
        {
            requestId,
            operationReason = "Crear una versión para validar nuevos accesos",
            rowVersion = Convert.ToBase64String(source.RowVersion ?? Array.Empty<byte>()),
            campaignName = "Nueva versión idempotente",
            description = "La misma solicitud no duplica datos.",
            scopeType = "Person",
            primaryScopeType = "Person",
            personIds = new[] { person.PublicId },
            ownerPersonId = person.PublicId,
            dueDate = DateTimeOffset.UtcNow.AddDays(15),
            policy = new { requireAllDecisions = true }
        });
        var audit = new RecordingAuditWriter();
        var service = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            null!,
            new EmptyCertificationScopeResolver(),
            new EffectiveAccessCalculationService(db),
            new TestCurrentSysUserService(),
            audit);

        var first = await service.CloneAsDraftAsync(source.PublicId, payload, CancellationToken.None);
        var repeated = await service.CloneAsDraftAsync(source.PublicId, payload, CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Created, first.Status);
        Assert.Equal(UseCaseHttpStatus.Created, repeated.Status);
        var clone = Assert.Single(await db.CertificationCampaigns.Where(x => x.SourceCertificationCampaignId == source.Id).ToListAsync());
        Assert.Equal(requestId, clone.CreationRequestId);
        Assert.Equal(2, clone.VersionNumber);
        using (var definition = JsonDocument.Parse(clone.ScopeJson))
            Assert.False(definition.RootElement.TryGetProperty("operationReason", out _));
        Assert.Equal(CertificationCampaignStatuses.Completed, source.Status);
        Assert.Equal(1, await db.CertificationCampaignEvents.CountAsync(x => x.CertificationCampaignId == clone.Id && x.Stage == "Cloned"));
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.Equal(1, audit.WriteCount);
    }

    [Fact]
    public async Task CampaignManagementHonorsOwnerAreaManagerCompanyAndAdministrator()
    {
        await using var db = CreateDatabase();
        var company = new Company { Code = "COMP-OWNER", Name = "Empresa propietaria" };
        var otherCompany = new Company { Code = "COMP-OTHER", Name = "Otra empresa" };
        db.AddRange(company, otherCompany);
        await db.SaveChangesAsync();
        var owner = new Person { EmployeeNumber = "EMP-OWNER", FirstName = "Olivia", LastName = "Propietaria", Email = "owner@example.test", CompanyId = company.Id };
        var manager = new Person { EmployeeNumber = "EMP-MANAGER", FirstName = "Mario", LastName = "Responsable", Email = "manager@example.test", CompanyId = company.Id };
        var outsider = new Person { EmployeeNumber = "EMP-OUT", FirstName = "Oscar", LastName = "Externo", Email = "outside@example.test", CompanyId = otherCompany.Id };
        db.AddRange(owner, manager, outsider);
        await db.SaveChangesAsync();
        var ownerUser = new SysUser { Username = "owner", DisplayName = "Owner", Email = owner.Email, PersonId = owner.Id };
        var managerUser = new SysUser { Username = "manager", DisplayName = "Manager", Email = manager.Email, PersonId = manager.Id };
        var outsiderUser = new SysUser { Username = "outsider", DisplayName = "Outsider", Email = outsider.Email, PersonId = outsider.Id };
        var administrator = new SysUser { Username = "administrador" };
        db.AddRange(ownerUser, managerUser, outsiderUser, administrator);
        var campaign = new CertificationCampaign
        {
            Code = "CRT-AUTH",
            Name = "Campaña gobernada",
            Description = "Prueba de propietario, rol y Empresa",
            ScopeJson = JsonSerializer.Serialize(new { dimensions = new[] { new { type = "Person", ids = new[] { owner.Id } } } }),
            Status = CertificationCampaignStatuses.Draft,
            CompanyId = company.Id,
            OwnerPersonId = owner.Id,
            VersionNumber = 1
        };
        db.Add(campaign);
        await db.SaveChangesAsync();

        await db.AssignInitialRoleAsync(ownerUser, SysRoleCodes.Certifier);
        await db.AssignInitialRoleAsync(managerUser, SysRoleCodes.AreaManager);
        await db.AssignInitialRoleAsync(outsiderUser, SysRoleCodes.Certifier);
        await db.AssignInitialRoleAsync(administrator, SysRoleCodes.SuperAdministrator);

        CertificationWorkbenchApplicationService ServiceFor(
            SysUser user,
            params string[] roles
        )
        {
            var actor = new TestCurrentSysUserService { SysUserPublicId = user.PublicId, Username = user.Username, Roles = roles };
            return new(
                new EfApplicationDataSession(db),
                null!,
                null!,
                new EmptyCertificationScopeResolver(),
                null!,
                actor,
                new RecordingAuditWriter(),
                permissions: new ResourcePermissionEvaluator(db, actor));
        }

        var ownerResult = await ServiceFor(ownerUser, SysRoleCodes.Certifier).GetDraftForEditAsync(campaign.PublicId, CancellationToken.None);
        var managerResult = await ServiceFor(managerUser, SysRoleCodes.AreaManager).GetDraftForEditAsync(campaign.PublicId, CancellationToken.None);
        var outsiderResult = await ServiceFor(outsiderUser, SysRoleCodes.Certifier).GetDraftForEditAsync(campaign.PublicId, CancellationToken.None);
        var outsiderDetail = await ServiceFor(outsiderUser, SysRoleCodes.Certifier).GetCampaignDetailAsync(campaign.PublicId, CancellationToken.None);
        var administratorResult = await ServiceFor(administrator, SysRoleCodes.SuperAdministrator).GetDraftForEditAsync(campaign.PublicId, CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Ok, ownerResult.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, managerResult.Status);
        Assert.Equal(UseCaseHttpStatus.NotFound, outsiderResult.Status);
        Assert.Equal(UseCaseHttpStatus.NotFound, outsiderDetail.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, administratorResult.Status);
    }

    [Fact]
    public void CampaignCreationRequestHasAUniqueIndex()
    {
        using var db = CreateDatabase();
        var entity = db.Model.FindEntityType(typeof(CertificationCampaign))
            ?? throw new InvalidOperationException("No se encontró el modelo de Campaign.");
        var requestIndex = entity.GetIndexes().Single(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(CertificationCampaign.CreationRequestId) }));

        Assert.True(requestIndex.IsUnique);
    }

    [Fact]
    public async Task FirstRunEventReceivesTheGeneratedRunIdentifier()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-TEST-RUN-EVENT",
            Name = "Certificación con evento de ejecución",
            Description = "Prueba de propagación de clave",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Running
        };
        db.Add(campaign);
        await db.SaveChangesAsync();

        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            RunNumber = "RUN-TEST-0001",
            Status = "Running"
        };
        db.Add(run);
        db.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRun = run,
            Stage = "EvaluationStarted",
            Message = "Inició la evaluación."
        });
        await db.SaveChangesAsync();

        Assert.True(run.Id > 0);
        Assert.Equal(run.Id, await db.CertificationCampaignEvents.Select(x => x.CertificationCampaignRunId).SingleAsync());
    }

    [Fact]
    public async Task ScheduledChangePersistsCampaignQueueAndEventTogether()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-TEST-0003",
            Name = "Certificación programada",
            Description = "Prueba de sincronización",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Scheduled,
            StartDate = DateTimeOffset.UtcNow.AddDays(1)
        };
        var queueItem = new ExecutionQueueItem
        {
            EntityType = nameof(CertificationCampaign),
            JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = campaign.StartDate.Value
        };
        db.AddRange(campaign, queueItem);
        await db.SaveChangesAsync();

        queueItem.EntityId = campaign.Id;
        var newStart = DateTimeOffset.UtcNow.AddDays(2);
        campaign.StartDate = newStart;
        queueItem.AvailableAt = newStart;
        db.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            Stage = "Rescheduled",
            Message = "Campaña y cola reprogramadas."
        });
        await db.SaveChangesAsync();

        Assert.Equal(newStart, await db.CertificationCampaigns.Select(x => x.StartDate).SingleAsync());
        Assert.Equal(newStart, await db.ExecutionQueueItems.Select(x => x.AvailableAt).SingleAsync());
        Assert.Equal("Rescheduled", await db.CertificationCampaignEvents.Select(x => x.Stage).SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DraftSchedulingCreatesOneQueueItemAndRepeatedRequestReturnsTheSameTransition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        AddImmediateSchedulePolicies(db);

        db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var company = new Company { Code = "COMP-SCHEDULE", Name = "Empresa programadora" };
        var platform = new TechnicalPlatform
        {
            Code = "PLATFORM-SCHEDULE",
            Name = "Plataforma programada",
            Type = "Directory",
            Status = "Active"
        };
        db.AddRange(company, platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-SCHEDULE",
            Name = "Acceso técnico programado",
            Type = TechnicalConnectionTypes.GenericRestApi,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var person = new Person
        {
            EmployeeNumber = "EMP-SCHEDULE",
            FirstName = "Ana",
            LastName = "Programadora",
            Email = "ana.programadora@example.test",
            CompanyId = company.Id
        };
        db.Add(person);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUser
            {
                Username = "ana.programadora",
                DisplayName = "Ana Programadora",
                Email = person.Email,
                PersonId = person.Id,
                IsActive = true
            },
            new Account
            {
                PersonId = person.Id,
                TechnicalPlatformId = platform.Id,
                Username = "ana.programadora",
                NormalizedUsername = "ANA.PROGRAMADORA",
                Status = "Active"
            },
            new Connector
            {
                Code = "CONN-SCHEDULE",
                Name = "Conector programado",
                Status = "Active",
                TechnicalConnectionId = technicalConnection.Id,
                ReadOnlyMode = true,
                OperationalConfigurationJson = "{}"
            });
        await db.SaveChangesAsync();

        var storedPayload = JsonSerializer.Serialize(new
        {
            scopeType = "Person",
            primaryScopeType = "Person",
            organizationScopeType = "Person",
            personIds = new[] { person.PublicId },
            policy = new { requireAllDecisions = true }
        });
        var campaign = new CertificationCampaign
        {
            Code = "CRT-SCHEDULE-DRAFT",
            Name = "Borrador programable",
            Description = "Prueba de transición gobernada",
            ScopeJson = storedPayload,
            Status = CertificationCampaignStatuses.Draft,
            CompanyId = company.Id,
            OwnerPersonId = person.Id,
            Schedule = "Draft"
        };
        db.Add(campaign);
        await db.SaveChangesAsync();

        var startAt = DateTimeOffset.UtcNow.AddDays(2);
        var request = JsonSerializer.SerializeToElement(new
        {
            startAt,
            rowVersion = Convert.ToBase64String(campaign.RowVersion)
        });
        var currentUser = new TestCurrentSysUserService();
        var audit = new RecordingAuditWriter();
        var service = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new EmptyCertificationScopeResolver(),
            new EffectiveAccessCalculationService(db),
            currentUser,
            audit);

        var first = await service.ScheduleDraftAsync(campaign.PublicId, request, CancellationToken.None);
        await ApplyScheduleAsync(db, service, campaign, first);
        var replayed = await service.ScheduleDraftAsync(campaign.PublicId, request, CancellationToken.None);
        campaign = await ReloadCampaignAsync(db, campaign.PublicId);
        var repeated = await service.ScheduleDraftAsync(campaign.PublicId, WithCurrentRowVersion(request, campaign), CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Accepted, first.Status);
        Assert.Equal(UseCaseHttpStatus.Accepted, replayed.Status);
        Assert.True(repeated.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(repeated));
        var conflict = await service.ReprogramScheduledAsync(campaign.PublicId, JsonSerializer.SerializeToElement(new PutCertificationCampaignScheduleRequest
        {
            StartAt = startAt.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ss"), Reason = "Cambio con versión obsoleta",
            RowVersion = Convert.FromBase64String(request.GetProperty("rowVersion").GetString()!)
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)), CancellationToken.None);
        Assert.True(conflict.Status == UseCaseHttpStatus.Conflict, JsonSerializer.Serialize(conflict));
        Assert.Equal(CertificationCampaignStatuses.Scheduled, campaign.Status);
        Assert.Equal(startAt, campaign.StartDate);
        var queueItem = Assert.Single(await db.ExecutionQueueItems
            .Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute).ToListAsync());
        Assert.Equal(campaign.Id, queueItem.EntityId);
        Assert.Equal(CertificationCampaignQueueJobTypes.Execute, queueItem.JobType);
        Assert.Equal(startAt, queueItem.AvailableAt);
        Assert.Equal(1, await db.CertificationCampaignEvents.CountAsync(x => x.CertificationCampaignId == campaign.Id && x.Stage == "Scheduled"));
        Assert.Equal(2, audit.WriteCount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecurrenceLifecycleIsIdempotentAuditedAndPreservesHistoricalRuns()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        AddImmediateSchedulePolicies(db);

        db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        await CertificationDraftTestData.AddPermissionAsync(db);
        var company = new Company { Code = "COMP-REC", Name = "Empresa recurrente" };
        var platform = new TechnicalPlatform
        {
            Code = "PLATFORM-REC",
            Name = "Plataforma recurrente",
            Type = "Directory",
            Status = "Active"
        };
        db.AddRange(company, platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-REC",
            Name = "Acceso técnico recurrente",
            Type = TechnicalConnectionTypes.GenericRestApi,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var owner = new Person
        {
            EmployeeNumber = "EMP-REC",
            FirstName = "Ana",
            LastName = "Recurrente",
            Email = "ana.recurrente@example.test",
            CompanyId = company.Id
        };
        db.Add(owner);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUser
            {
                Username = "ana.recurrente",
                DisplayName = "Ana Recurrente",
                Email = owner.Email,
                PersonId = owner.Id,
                IsActive = true
            },
            new Account
            {
                PersonId = owner.Id,
                TechnicalPlatformId = platform.Id,
                Username = "ana.recurrente",
                NormalizedUsername = "ANA.RECURRENTE",
                Status = "Active"
            },
            new Connector
            {
                Code = "CONN-REC",
                Name = "Conector recurrente",
                Status = "Active",
                TechnicalConnectionId = technicalConnection.Id,
                ReadOnlyMode = true,
                OperationalConfigurationJson = "{}"
            });
        await db.SaveChangesAsync();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-REC-LIFECYCLE",
            Name = "Certificación recurrente gobernada",
            Description = "Prueba integral del ciclo recurrente",
            ScopeJson = JsonSerializer.Serialize(new
            {
                scopeType = "Person",
                primaryScopeType = "Person",
                personIds = new[] { owner.PublicId }
            }),
            Status = CertificationCampaignStatuses.Draft,
            CompanyId = company.Id,
            OwnerPersonId = owner.Id,
            Schedule = "Draft",
            EvaluationVersion = CertificationEvaluationVersions.Current
        };
        db.Add(campaign);
        await db.SaveChangesAsync();

        var futureStart = DateTime.UtcNow.AddDays(10);
        var recurrenceStart = new DateTime(futureStart.Year, futureStart.Month, futureStart.Day, futureStart.Hour, futureStart.Minute, 0, DateTimeKind.Unspecified);
        var schedulePayload = JsonSerializer.SerializeToElement(new PutCertificationCampaignDraftRequest
        {
            ScopeDefinition = CertificationDraftTestData.Scope(), CampaignName = campaign.Name, Description = campaign.Description,
            OwnerPersonId = owner.PublicId, ExecutionMode = "Recurring", RecurrenceFrequency = CertificationRecurrenceFrequencies.Monthly,
            RecurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth, RecurrenceDayOfMonth = recurrenceStart.Day,
            RecurrenceMonthInterval = 1, RecurrenceStartLocal = recurrenceStart.ToString("yyyy-MM-ddTHH:mm"),
            RecurrenceEndLocalDate = recurrenceStart.AddMonths(6).ToString("yyyy-MM-dd"), RecurrenceMaxOccurrences = 6, RowVersion = campaign.RowVersion
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var currentUser = new TestCurrentSysUserService();
        var audit = new RecordingAuditWriter();
        var service = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db),
            null!,
            new ExecutionQueueService(db, currentUser),
            new EmptyCertificationScopeResolver(),
            new EffectiveAccessCalculationService(db),
            currentUser,
            audit);

        service = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), null!,
            new ExecutionQueueService(db, currentUser), new CertificationScopeResolver(db, null!), new EffectiveAccessCalculationService(db), currentUser, audit);
        var updatedDraft = await service.UpdateDraftAsync(campaign.PublicId, schedulePayload, CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Ok, updatedDraft.Status);
        Assert.Equal(CertificationCampaignStatuses.Draft, campaign.Status);
        Assert.Equal(CertificationRecurrenceFrequencies.Monthly, campaign.RecurrenceFrequency);
        Assert.Equal(0, campaign.RecurrenceRevision);
        Assert.Equal(string.Empty, campaign.RecurrenceStatus);
        Assert.Null(campaign.NextOccurrenceAt);

        var activationPayload = JsonSerializer.SerializeToElement(new
        {
            recurrenceFrequency = CertificationRecurrenceFrequencies.Monthly,
            recurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
            recurrenceDayOfMonth = recurrenceStart.Day,
            recurrenceMonthInterval = 1,
            recurrenceStartLocal = recurrenceStart,
            recurrenceEndLocalDate = recurrenceStart.AddMonths(6).ToString("yyyy-MM-dd"),
            recurrenceMaxOccurrences = 6,
            rowVersion = Convert.ToBase64String(campaign.RowVersion)
        });
        var activated = await service.ScheduleDraftAsync(campaign.PublicId, activationPayload, CancellationToken.None);
        await ApplyScheduleAsync(db, service, campaign, activated);
        var replayed = await service.ScheduleDraftAsync(campaign.PublicId, activationPayload, CancellationToken.None);
        campaign = await ReloadCampaignAsync(db, campaign.PublicId);
        var repeated = await service.ScheduleDraftAsync(campaign.PublicId, WithCurrentRowVersion(activationPayload, campaign), CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Accepted, activated.Status);
        Assert.Equal(UseCaseHttpStatus.Accepted, replayed.Status);
        Assert.True(repeated.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(repeated));
        var conflict = await service.PauseRecurrenceAsync(campaign.PublicId, JsonSerializer.SerializeToElement(new
        {
            reason = "Pausa con versión obsoleta", rowVersion = activationPayload.GetProperty("rowVersion").GetString()
        }), CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Conflict, conflict.Status);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, campaign.RecurrenceStatus);
        Assert.Equal(CertificationRecurrenceFrequencies.Monthly, campaign.RecurrenceFrequency);
        Assert.Equal(1, campaign.RecurrenceRevision);
        Assert.Equal($"{recurrenceStart.Minute} {recurrenceStart.Hour} {recurrenceStart.Day} * *", campaign.Schedule);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType == CertificationCampaignQueueJobTypes.Execute));
        Assert.Equal(1, await db.CertificationCampaignEvents.CountAsync(x => x.Stage == "RecurrenceActivated"));
        Assert.Contains("\"recurrenceFrequency\":\"Monthly\"", campaign.ScopeJson, StringComparison.Ordinal);

        var historicalRun = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            RunNumber = "RUN-REC-HISTORICAL",
            Status = CertificationCampaignRunStatuses.Verified,
            ScheduledOccurrenceAt = campaign.NextOccurrenceAt,
            RecurrenceRevision = campaign.RecurrenceRevision,
            CompanyIdSnapshot = campaign.CompanyId,
            OwnerPersonIdSnapshot = campaign.OwnerPersonId,
            RecurrenceCronExpressionSnapshot = campaign.Schedule,
            EvaluationVersion = campaign.EvaluationVersion,
            ScopeSnapshotJson = "{\"frozen\":true}"
        };
        db.Add(historicalRun);
        await db.SaveChangesAsync();
        var reprogrammedStart = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(20), DateTimeKind.Unspecified);
        var reprogrammed = await service.ReprogramScheduledAsync(
            campaign.PublicId,
            JsonSerializer.SerializeToElement(new
            {
                startAt = (string?)null,
                recurrenceWeekDay = (string?)null,
                recurrenceWeekOrdinal = (string?)null,
                recurrenceFrequency = CertificationRecurrenceFrequencies.Monthly,
                recurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
                recurrenceDayOfMonth = reprogrammedStart.Day,
                recurrenceMonthInterval = 3,
                recurrenceMonth = reprogrammedStart.Month,
                recurrenceStartLocal = reprogrammedStart,
                recurrenceEndLocalDate = reprogrammedStart.AddYears(1).ToString("yyyy-MM-dd"),
                recurrenceMaxOccurrences = 4,
                reason = "Nuevo calendario trimestral",
                rowVersion = Convert.ToBase64String(campaign.RowVersion)
            }),
            CancellationToken.None);

        await ApplyScheduleAsync(db, service, campaign, reprogrammed);
        campaign = await ReloadCampaignAsync(db, campaign.PublicId);
        Assert.Equal(2, campaign.RecurrenceRevision);
        Assert.Equal(CertificationRecurrenceFrequencies.Monthly, campaign.RecurrenceFrequency);
        Assert.Equal(3, campaign.RecurrenceMonthInterval);
        Assert.Equal(1, historicalRun.RecurrenceRevision);
        Assert.NotEqual(historicalRun.RecurrenceCronExpressionSnapshot, campaign.Schedule);
        async Task<JsonElement> ControlPayload(string reason)
        {
            campaign = await ReloadCampaignAsync(db, campaign.PublicId);
            return JsonSerializer.SerializeToElement(new
            {
                reason,
                rowVersion = Convert.ToBase64String(campaign.RowVersion)
            });
        }

        var paused = await service.PauseRecurrenceAsync(campaign.PublicId, await ControlPayload("Mantenimiento"), CancellationToken.None);
        await ApplyScheduleAsync(db, service, campaign, paused);
        var resumed = await service.ResumeRecurrenceAsync(campaign.PublicId, await ControlPayload("Mantenimiento finalizado"), CancellationToken.None);
        await ApplyScheduleAsync(db, service, campaign, resumed);
        var cancelled = await service.CancelRecurrenceAsync(campaign.PublicId, await ControlPayload("Fin de vigencia"), CancellationToken.None);
        await ApplyScheduleAsync(db, service, campaign, cancelled);
        campaign = await ReloadCampaignAsync(db, campaign.PublicId);

        Assert.Equal(CertificationCampaignRecurrenceStatuses.Cancelled, campaign.RecurrenceStatus);
        Assert.Null(campaign.NextOccurrenceAt);
        Assert.Equal(CertificationCampaignStatuses.Cancelled, campaign.Status);
        var persistedRun = Assert.Single(await db.CertificationCampaignRuns.ToListAsync());
        Assert.Equal("{\"frozen\":true}", persistedRun.ScopeSnapshotJson);
        Assert.Equal(CertificationCampaignRunStatuses.Verified, persistedRun.Status);
        Assert.Equal(1, persistedRun.RecurrenceRevision);
        Assert.Equal(CertificationEvaluationVersions.Current, persistedRun.EvaluationVersion);
        Assert.Equal(11, audit.WriteCount);
        Assert.Equal(6, await db.CertificationCampaignEvents.CountAsync());
    }

    [Fact]
    public void RecurringRunsHaveAUniqueOccurrenceIndex()
    {
        using var db = CreateDatabase();
        var entity = db.Model.FindEntityType(typeof(CertificationCampaignRun))
            ?? throw new InvalidOperationException("No se encontró el modelo de CertificationCampaignRun.");
        var index = entity.GetIndexes().Single(candidate => candidate.Properties.Select(property => property.Name)
            .SequenceEqual(new[]
            {
                nameof(CertificationCampaignRun.CertificationCampaignId),
                nameof(CertificationCampaignRun.RecurrenceRevision),
                nameof(CertificationCampaignRun.ScheduledOccurrenceAt)
            }));

        Assert.True(index.IsUnique);
        Assert.Contains("RecurrenceRevision", index.GetFilter(), StringComparison.Ordinal);
        Assert.Contains("ScheduledOccurrenceAt", index.GetFilter(), StringComparison.Ordinal);
    }

    private sealed class FailingAgileStore(Exception failure) : IAgileGovernanceStore
    {
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(AgileReadModel model,
            IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken cancellationToken = default)
            => Task.FromException<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(failure);

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => throw failure;
        public Task<AgileDashboardCounters> GetDashboardCountersAsync(CancellationToken cancellationToken = default) => throw failure;
        public Task<IReadOnlyDictionary<string, object?>> GetCatalogAsync(CancellationToken cancellationToken = default) => throw failure;
        public Task<IReadOnlyDictionary<string, object?>> GetLookupsAsync(CancellationToken cancellationToken = default) => throw failure;
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(long? personId,
            string? tribe, int pageSize, CancellationToken cancellationToken = default) => throw failure;
        public Task ExecuteAsync(AgileCommand command, IReadOnlyDictionary<string, object?> parameters,
            CancellationToken cancellationToken = default) => throw failure;
    }

    // El producto decide el modo de agenda. La propuesta aceptada todavía
    // reserva la campaña hasta que el Worker aplica la transición.
    private static async Task ApplyScheduleAsync(SataxisDbContext db, CertificationWorkbenchApplicationService service,
        CertificationCampaign campaign, UseCaseResponse response)
    {
        Assert.True(response.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(response));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == campaign.Id
            && x.EntityType == nameof(CertificationCampaign) && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && x.Status != ExecutionQueueStatuses.Completed);
        Assert.False(await db.ApprovalWorkflows.AnyAsync(x => x.SourceId == task.PublicId));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyScheduleByInternalTaskIdAsync(task.Id);
        await service.ApplyScheduleByInternalTaskIdAsync(task.Id);
        await db.Entry(task).ReloadAsync();
        task.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
    }

    private static async Task<CertificationCampaign> ReloadCampaignAsync(SataxisDbContext db, Guid id)
    {
        db.ChangeTracker.Clear();
        return await db.CertificationCampaigns.SingleAsync(x => x.PublicId == id);
    }

    private static JsonElement WithCurrentRowVersion(JsonElement body, CertificationCampaign campaign)
    {
        var values = System.Text.Json.Nodes.JsonNode.Parse(body.GetRawText())!.AsObject();
        values["rowVersion"] = Convert.ToBase64String(campaign.RowVersion);
        return JsonSerializer.SerializeToElement(values);
    }

    private static void AddImmediateSchedulePolicies(SataxisDbContext db)
    {
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.Schedule,
            ExecutionOperationTypes.RunManually, ExecutionOperationTypes.PauseSchedule, ExecutionOperationTypes.ResumeSchedule,
            ExecutionOperationTypes.CancelSchedule, ExecutionOperationTypes.UpdateAttributes })
            db.Add(new ActionGovernancePolicy { Code = "TEST-" + operation, Name = "Agenda inmediata de prueba", EntityType = nameof(CertificationCampaign),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, RequiredApprovalCount = 0,
                Status = GovernancePolicyStatuses.Active });
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("certification-workbench-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        AddImmediateSchedulePolicies(db);

        db.Add(new SystemParameter
        {
            Key = SystemTimeZoneParameter.Key,
            Value = TimeZoneInfo.Utc.Id,
            ValueType = "String",
            Group = "General",
            Description = "Zona horaria fija de prueba.",
            IsEditable = false
        });
        db.SaveChanges();
        return db;
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; init; }
        public string Username { get; init; } = "sataxis-idempotency-test";
        public IReadOnlyList<string> Roles { get; init; } = new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "SATAxisTest";
        public string CorrelationId => "certification-idempotency";
        public string RequestPath => "/api/certificationworkbench/campaigns/clone";
        public string HttpMethod => "POST";
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public int WriteCount { get; private set; }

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
            WriteCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class EmptyCertificationScopeResolver : ICertificationScopeResolver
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
            throw new NotSupportedException();
        }
    }
}

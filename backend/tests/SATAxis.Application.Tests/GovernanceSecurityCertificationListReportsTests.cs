using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class GovernanceSecurityCertificationListReportsTests
{
    [Fact]
    public async Task ExportsAllSecurityGovernanceAndCertificationCatalogListsWithSpanishColumnsAndSingleSheetExcel()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sec-gov-cert-list-reports-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        var person = new Person
        {
            Id = 10,
            PublicId = Guid.NewGuid(),
            FirstName = "Sofía",
            LastName = "Méndez",
            EmployeeNumber = "LEG-700",
            Email = "sofia.mendez@empresa.test",
            EmploymentStatus = "Active"
        };
        var sysRole = new SysRole
        {
            Id = 20,
            PublicId = Guid.NewGuid(),
            Code = "AUDITOR",
            Name = "Auditor",
            IsSystemRole = true,
            IsActive = true
        };
        var sysGroup = new SysGroup
        {
            Id = 30,
            PublicId = Guid.NewGuid(),
            Code = "GRP-AUD",
            Name = "Grupo Auditoría",
            GroupSource = "Internal",
            IsActive = true
        };
        var sysUser = new SysUser
        {
            Id = 40,
            PublicId = Guid.NewGuid(),
            Username = "smendez",
            DisplayName = "Sofía Méndez",
            Email = "sofia.mendez@empresa.test",
            UserType = "Internal",
            IsActive = true,
            PersonId = person.Id
        };
        var userRole = new SysUserRole
        {
            Id = 41,
            SysUserId = sysUser.Id,
            SysRoleId = sysRole.Id
        };
        var groupRole = new SysGroupRole
        {
            Id = 42,
            SysGroupId = sysGroup.Id,
            SysRoleId = sysRole.Id
        };

        var platform = new TechnicalPlatform
        {
            Id = 50,
            PublicId = Guid.NewGuid(),
            Code = "PLAT-SAP",
            Name = "SAP ERP",
            Type = "Application",
            Criticality = "Critical",
            Status = "Active"
        };
        var app = new BusinessApplication
        {
            Id = 51,
            PublicId = Guid.NewGuid(),
            Code = "APP-FIN",
            Name = "Finanzas SAP",
            Criticality = "High",
            Status = "Active"
        };
        var account = new Account
        {
            Id = 52,
            PublicId = Guid.NewGuid(),
            Username = "smendez_sap",
            NormalizedUsername = "SMENDEZ_SAP",
            TechnicalPlatformId = platform.Id,
            PersonId = person.Id,
            Status = "Active"
        };

        var queueItem = new ExecutionQueueItem
        {
            Id = 60,
            PublicId = Guid.NewGuid(),
            JobType = "ModelChange",
            OperationType = "Update",
            EntityType = "Person",
            ProgressMessage = "Actualizar identidad Sofía Méndez",
            Status = "PendingApproval",
            ProgressPercent = 25,
            CreatedAt = new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero),
            AvailableAt = new DateTimeOffset(2026, 11, 18, 10, 5, 0, TimeSpan.Zero)
        };
        var remediationTask = new AccessRemediationTask
        {
            Id = 61,
            PublicId = Guid.NewGuid(),
            TaskNumber = "REM-0001",
            RemediationType = "ManualRevoke",
            Status = "PendingExecution",
            PersonId = person.Id,
            AccountId = account.Id,
            BusinessApplicationId = app.Id,
            CreatedAt = new DateTimeOffset(2026, 11, 18, 11, 0, 0, TimeSpan.Zero)
        };
        var actionPolicy = new ActionGovernancePolicy
        {
            Id = 62,
            PublicId = Guid.NewGuid(),
            Code = "POL-DEL-PERSON",
            Name = "Baja de Identidad",
            EntityType = "Person",
            OperationType = "Delete",
            ExecutionMode = "Governed",
            RequiredApprovalCount = 0,
            Status = "Active"
        };
        var accessPolicy = new AccessGovernancePolicy
        {
            Id = 63,
            PublicId = Guid.NewGuid(),
            Code = "POL-ACC-SAP",
            Name = "Accesos Críticos SAP",
            TechnicalPlatformId = platform.Id,
            RequiredApprovalCount = 0,
            RequiresEvidence = true,
            AppliesToGrant = true,
            AppliesToRevoke = false,
            MinimumCriticality = "High",
            Status = "Active"
        };

        var campaign = new CertificationCampaign
        {
            Id = 70,
            PublicId = Guid.NewGuid(),
            Code = "CERT-Q4",
            Name = "Certificación Q4 2026",
            Type = "OrganizationalToTechnical",
            Schedule = "0 9 1 * *",
            Status = "Active"
        };
        var run = new CertificationCampaignRun
        {
            Id = 71,
            PublicId = Guid.NewGuid(),
            CertificationCampaignId = campaign.Id,
            RunNumber = "RUN-2026-01",
            TriggerSource = "Schedule",
            Status = "Completed",
            StartedAt = new DateTimeOffset(2026, 11, 19, 9, 0, 0, TimeSpan.Zero),
            FinishedAt = new DateTimeOffset(2026, 11, 19, 9, 15, 0, TimeSpan.Zero),
            EvaluatedCount = 42,
            MissingCount = 2,
            ExcessCount = 3
        };
        var deviation = new AccessDeviation
        {
            Id = 72,
            PublicId = Guid.NewGuid(),
            DeviationNumber = "DEV-0001",
            DeviationType = "ExcessAccess",
            Severity = "High",
            Status = "Open",
            PersonId = person.Id,
            AccountId = account.Id,
            TechnicalPlatformId = platform.Id,
            BusinessApplicationId = app.Id,
            Description = "Acceso excedente en SAP",
            SourceDetectedAt = new DateTimeOffset(2026, 11, 19, 9, 10, 0, TimeSpan.Zero)
        };
        var exception = new AccessPolicyException
        {
            Id = 73,
            PublicId = Guid.NewGuid(),
            AccessDeviationId = deviation.Id,
            Justification = "Proyecto de cierre anual",
            ExpiresAt = new DateTimeOffset(2026, 12, 31, 23, 59, 0, TimeSpan.Zero),
            Status = "Active"
        };

        db.Persons.Add(person);
        db.SysRoles.Add(sysRole);
        db.SysGroups.Add(sysGroup);
        db.SysUsers.Add(sysUser);
        db.SysUserRoles.Add(userRole);
        db.SysGroupRoles.Add(groupRole);
        db.TechnicalPlatforms.Add(platform);
        db.BusinessApplications.Add(app);
        db.Accounts.Add(account);
        db.ExecutionQueueItems.Add(queueItem);
        db.AccessRemediationTasks.Add(remediationTask);
        db.ActionGovernancePolicies.Add(actionPolicy);
        db.AccessGovernancePolicies.Add(accessPolicy);
        db.CertificationCampaigns.Add(campaign);
        db.CertificationCampaignRuns.Add(run);
        db.AccessDeviations.Add(deviation);
        db.AccessPolicyExceptions.Add(exception);
        await db.SaveChangesAsync();

        var service = new ReportService(db, new FixedTimeZoneProvider());

        // Block 1: SysUsers (+ CSV + single-sheet Excel), SysGroups, SysRoles
        var userFilters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["roleIds"] = sysRole.PublicId.ToString(),
            ["status"] = "active"
        });
        var sysUsersReport = await service.QueryAsync(new ReportQueryRequest("LIST_SYS_USERS", FiltersJson: userFilters, Page: 1, PageSize: 10));
        Assert.Equal("Listado de Usuarios del sistema", sysUsersReport.Title);
        var userRow = Assert.Single(sysUsersReport.Items);
        Assert.Equal("smendez\nSofía Méndez", userRow["nombre"]);
        Assert.Equal("smendez\nSofía Méndez", userRow["usuario"]);
        Assert.Equal("Auditor", userRow["roles_asignados"]);
        Assert.Equal("Interno", userRow["tipo"]);

        var excel = await service.GenerateAsync(new GenerateReportRequest("LIST_SYS_USERS", "EXCEL", FiltersJson: userFilters));
        Assert.Equal("Completed", excel.Status);
        var excelRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(item => item.PublicId == excel.Id);
        using var workbookStream = new MemoryStream(Convert.FromBase64String(excelRun.Content["base64:".Length..]));
        using var workbook = new ZipArchive(workbookStream, ZipArchiveMode.Read);
        using var workbookReader = new StreamReader(Assert.IsType<ZipArchiveEntry>(workbook.GetEntry("xl/workbook.xml")).Open());
        var workbookXml = await workbookReader.ReadToEndAsync();
        Assert.DoesNotContain("Resumen", workbookXml, StringComparison.Ordinal);
        Assert.Contains("Resultados", workbookXml, StringComparison.Ordinal);

        var sysGroupsReport = await service.QueryAsync(new ReportQueryRequest("LIST_SYS_GROUPS", Page: 1, PageSize: 10));
        Assert.Equal("Grupo Auditoría", Assert.Single(sysGroupsReport.Items)["nombre"]);

        var sysRolesReport = await service.QueryAsync(new ReportQueryRequest("LIST_SYS_ROLES", Page: 1, PageSize: 10));
        var roleRow = Assert.Single(sysRolesReport.Items);
        Assert.Equal("Auditor", roleRow["nombre"]);
        Assert.Equal("1 usuario · 1 grupo", roleRow["asignaciones"]);

        // Block 2: Change Tasks, Remediation Tasks, Action Policies, Access Policies
        var modelTasksReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCESS_CHANGE_TASKS", Page: 1, PageSize: 10));
        var modelTaskRow = Assert.Single(modelTasksReport.Items);
        Assert.Equal("Actualizar identidad Sofía Méndez", modelTaskRow["operacion"]);
        Assert.Equal("Modificación", modelTaskRow["accion"]);
        Assert.Equal("Pendiente de aprobación", modelTaskRow["estado"]);

        var remTasksReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCESS_REMEDIATION_TASKS", Page: 1, PageSize: 10));
        var remRow = Assert.Single(remTasksReport.Items);
        Assert.Equal("REM-0001", remRow["numero_tarea"]);
        Assert.Equal("Revocar acceso", remRow["operacion"]);
        Assert.Equal("Sofía Méndez", remRow["persona"]);

        var actionPoliciesReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACTION_GOVERNANCE_POLICIES", Page: 1, PageSize: 10));
        var apRow = Assert.Single(actionPoliciesReport.Items);
        Assert.Equal("Baja de Identidad", apRow["nombre"]);
        Assert.Equal("Según la operación", apRow["modo_ejecucion"]);
        Assert.Equal("No requiere aprobación", apRow["requisitos"]);

        var accessPoliciesReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCESS_GOVERNANCE_POLICIES", Page: 1, PageSize: 10));
        var accPolRow = Assert.Single(accessPoliciesReport.Items);
        Assert.Equal("Accesos Críticos SAP", accPolRow["nombre"]);
        Assert.Equal("Plataforma: SAP ERP", accPolRow["alcance"]);
        Assert.Equal("Incluida", accPolRow["otorgamiento"]);
        Assert.Equal("No incluida", accPolRow["revocacion"]);

        // Block 3: Certification Campaigns, Certification Runs, Access Deviations, Access Policy Exceptions
        var campaignsReport = await service.QueryAsync(new ReportQueryRequest("LIST_CERTIFICATION_CAMPAIGNS", Page: 1, PageSize: 10));
        var campRow = Assert.Single(campaignsReport.Items);
        Assert.Equal("Certificación Q4 2026", campRow["nombre"]);
        Assert.Equal("Programada", campRow["modo_ejecucion"]);

        var runsReport = await service.QueryAsync(new ReportQueryRequest("LIST_CERTIFICATION_RUNS", Page: 1, PageSize: 10));
        var runRow = Assert.Single(runsReport.Items);
        Assert.Equal("Certificación Q4 2026", runRow["campaña"]);
        Assert.Equal("42", runRow["items_evaluados"]);
        Assert.Equal("5", runRow["desvios_detectados"]);

        var deviationsReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCESS_DEVIATIONS", Page: 1, PageSize: 10));
        var devRow = Assert.Single(deviationsReport.Items);
        Assert.Equal("DEV-0001", devRow["deteccion"]);
        Assert.Equal("Acceso excedente", devRow["tipo"]);
        Assert.Equal("Abierto", devRow["estado"]);

        var exceptionsReport = await service.QueryAsync(new ReportQueryRequest("LIST_ACCESS_POLICY_EXCEPTIONS", Page: 1, PageSize: 10));
        var excRow = Assert.Single(exceptionsReport.Items);
        Assert.Equal("Proyecto de cierre anual", excRow["justificacion"]);
        Assert.Equal("Vigente", excRow["estado"]);
    }

    private sealed class FixedTimeZoneProvider : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(TimeZoneInfo.Utc);

        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor("UTC", "UTC", "UTC", "+00:00", now, now.UtcDateTime));
        }
    }
}

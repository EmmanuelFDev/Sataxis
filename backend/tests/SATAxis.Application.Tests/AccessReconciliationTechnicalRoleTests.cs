using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessReconciliationTechnicalRoleTests
{
    [Fact]
    public async Task UnmappedSqlAccessesWithTheSameRoleInTwoApplicationsCreateTwoDeviations()
    {
        await using var db = CreateDb();
        var model = await CreatePhysicalRoleModelAsync(db, TechnicalRoleOperationTargetScopes.RoleOnly);
        var capture = new ConnectorRun { ConnectorId = model.Connector.Id,
            TechnicalConnectionId = model.Connector.TechnicalConnectionId, TechnicalPlatformId = model.Platform.Id,
            Status = ConnectorRunStatuses.Completed, DryRun = false };
        var run = new AccessReconciliationRun { RunNumber = "REC-SCOPED-SQL", Status = "Running" };
        db.AddRange(capture, run);
        await db.SaveChangesAsync();
        db.ConnectorRawSnapshots.Add(new ConnectorRawSnapshot { ConnectorRunId = capture.Id,
            SourceType = "SqlAccessInventory", ContentJson = """{"coverage":"Complete"}""" });
        var table = new ConnectorAccessMechanismConfiguration { Kind = "SqlEntitlementTable", Table = "RoleUsuarios",
            AccessColumn = "RolID", ApplicationColumn = "SisID", ApplicationIdentifierType = "Int32" };
        db.DetectedTechnicalAccesses.AddRange(new[] { "652", "733" }.Select(applicationId =>
            new DetectedTechnicalAccess
            {
                ConnectorRunId = capture.Id, PersonId = model.Person.Id, AccountId = model.Account.Id,
                TechnicalPlatformId = model.Platform.Id, ExternalTechnicalAccessId = "4",
                TechnicalAccessCode = "4", TechnicalAccessName = "4", Source = "SQLUnmapped",
                RawJson = JsonSerializer.Serialize(new ExternalSqlAccessObservation(model.Account.Username,
                    applicationId, "4", "", table.Kind, SqlTableApplicationIdentifier.Scope(table, applicationId)))
            }));
        await db.SaveChangesAsync();

        await new AccessReconciliationEngine(db).ExecuteAsync(run, null, null, capture.Id, default);

        Assert.Equal(2, await db.AccessDeviations.CountAsync(x =>
            x.DeviationType == AccessDeviationTypes.UnknownExternalAccess));
    }

    [Fact]
    public async Task DesiredPhysicalRoleMissingCreatesRoleResultAndDeviation()
    {
        await using var db = CreateDb();
        var model = await CreatePhysicalRoleModelAsync(db, TechnicalRoleOperationTargetScopes.RoleOnly);
        var assignment = new AccountTechnicalRoleAssignment
        {
            AccountId = model.Account.Id,
            TechnicalRoleId = model.Role.Id,
            DesiredState = TechnicalAccessAssignmentStates.Present,
            ObservedState = TechnicalAccessAssignmentStates.Absent,
            LastObservedAt = DateTimeOffset.UtcNow,
            EvidenceReference = "query-role-absent"
        };
        var run = new AccessReconciliationRun { RunNumber = "REC-ROLE-MISSING", Status = "Running" };
        db.AddRange(assignment, run);
        await db.SaveChangesAsync();

        await new AccessReconciliationEngine(db).ExecuteAsync(run, null, null, null, default);

        var result = await db.AccessReconciliationResults.SingleAsync();
        Assert.Equal("MissingRequiredAccess", result.ResultType);
        Assert.Equal(model.Role.Id, result.TechnicalRoleId);
        Assert.Null(result.TechnicalPermissionId);
        var deviation = await db.AccessDeviations.SingleAsync();
        Assert.Equal(AccessDeviationTypes.MissingRequiredAccess, deviation.DeviationType);
        Assert.Equal(model.Role.Id, deviation.TechnicalRoleId);
    }

    [Fact]
    public async Task MatrixRoleOnlyComparesParentOnceWithoutDerivedPermissionResult()
    {
        await using var db = CreateDb();
        var model = await CreatePhysicalRoleModelAsync(db, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permissionResource = new TechnicalAccessResource
        {
            Code = "RES-P1",
            TechnicalConnectionId = model.Connector.TechnicalConnectionId,
            BusinessApplicationId = model.Application.Id
        };
        db.Add(permissionResource);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "P1",
            Name = "Permiso P1",
            TechnicalAccessResourceId = permissionResource.Id,
            BusinessApplicationId = model.Application.Id,
            ConnectorId = model.Connector.Id,
            Status = "Active"
        };
        db.Add(permission);
        await db.SaveChangesAsync();
        db.Add(new TechnicalRolePermission
        {
            TechnicalRoleId = model.Role.Id,
            TechnicalPermissionId = permission.Id
        });
        var matrixGroup = new MatrixGroup
        {
            Code = "MATRIX-GROUP-ROLE",
            Name = "Grupo de matriz por Rol"
        };
        db.Add(matrixGroup);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix
        {
            Id = 10001,
            Code = "MATRIX-ROLE",
            Name = "Matriz por Rol",
            MatrixGroupId = matrixGroup.Id,
            Status = SecurityMatrixStatuses.Published
        };
        db.Add(matrix);
        await db.SaveChangesAsync();
        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Published
        };
        db.Add(version);
        await db.SaveChangesAsync();
        matrix.PublishedVersionId = version.Id;
        await db.SaveChangesAsync();
        db.AddRange(
            new SecurityMatrixRow
            {
                SecurityMatrixVersionId = version.Id,
                RowNumber = 1,
                AccountId = model.Account.Id,
                PersonId = model.Account.PersonId,
                TechnicalRoleId = model.Role.Id,
                ExpectedAccessType = "Required",
                Status = "Active"
            },
            new AccountTechnicalRoleAssignment
            {
                AccountId = model.Account.Id,
                TechnicalRoleId = model.Role.Id,
                DesiredState = TechnicalAccessAssignmentStates.Present,
                ObservedState = TechnicalAccessAssignmentStates.Present,
                LastObservedAt = DateTimeOffset.UtcNow,
                EvidenceReference = "query-parent-present"
            },
            new ApplicationConnectorAccountRecipient
            {
                PersonId = model.Person.Id,
                BusinessApplicationConnectorId = model.ApplicationConnector.Id,
                AccountTechnicalConnectionId = model.AccountTechnicalConnection.Id,
                Status = "Active"
            });
        var run = new AccessReconciliationRun
        {
            RunNumber = "REC-MATRIX-ROLE",
            SecurityMatrixId = matrix.Id,
            SecurityMatrixVersionId = version.Id,
            Status = "Running"
        };
        db.Add(run);
        await db.SaveChangesAsync();

        await new AccessReconciliationEngine(db).ExecuteAsync(
            run,
            matrix.Id,
            version.Id,
            null,
            default);

        var result = await db.AccessReconciliationResults.SingleAsync();
        Assert.Equal("Match", result.ResultType);
        Assert.Equal(model.Role.Id, result.TechnicalRoleId);
        Assert.Null(result.TechnicalPermissionId);
        Assert.Empty(await db.AccessDeviations.ToListAsync());
        var matrixSource = await db.AccountTechnicalRoleAssignmentSources.SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow, matrixSource.SourceType);
        Assert.Equal(model.Role.Id, matrixSource.RequestedTechnicalRoleId);
        Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToListAsync());
    }

    [Fact]
    public async Task ChangedPhysicalDefinitionKeepsPreviousDeviationAndItsHistorySeparate()
    {
        await using var db = CreateDb();
        var model = await CreatePhysicalRoleModelAsync(db, TechnicalRoleOperationTargetScopes.RoleOnly);
        db.Add(new AccountTechnicalRoleAssignment { AccountId = model.Account.Id, TechnicalRoleId = model.Role.Id,
            DesiredState = "Present", ObservedState = "Absent", LastObservedAt = DateTimeOffset.UtcNow });
        var firstRun = new AccessReconciliationRun { RunNumber = "REC-1", Status = "Running" };
        db.Add(firstRun); await db.SaveChangesAsync();
        await new AccessReconciliationEngine(db).ExecuteAsync(firstRun, null, null, null, default);
        var previous = await db.AccessDeviations.SingleAsync(); var previousCase = previous.AccessDeviationCaseId;
        model.Role.AccessRight = "UPDATE"; await db.SaveChangesAsync();
        var secondRun = new AccessReconciliationRun { RunNumber = "REC-2", Status = "Running" };
        db.Add(secondRun); await db.SaveChangesAsync();
        await new AccessReconciliationEngine(db).ExecuteAsync(secondRun, null, null, null, default);
        Assert.Equal(2, await db.AccessDeviationCases.CountAsync());
        Assert.Equal(2, await db.AccessDeviations.CountAsync());
        Assert.Equal(previousCase, previous.AccessDeviationCaseId);
        Assert.Equal(firstRun.Id, previous.AccessReconciliationRunId);
        Assert.Equal(AccessDeviationStatuses.Open, previous.Status);
        Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
    }

    [Fact]
    public async Task RepeatedReconciliationKeepsOriginalRunOfEachDetection()
    {
        await using var db = CreateDb();
        var model = await CreatePhysicalRoleModelAsync(db, TechnicalRoleOperationTargetScopes.RoleOnly);
        db.Add(new AccountTechnicalRoleAssignment { AccountId = model.Account.Id, TechnicalRoleId = model.Role.Id,
            DesiredState = "Present", ObservedState = "Absent", LastObservedAt = DateTimeOffset.UtcNow });
        var runs = new[] { new AccessReconciliationRun { RunNumber = "REC-1", Status = "Running" },
            new AccessReconciliationRun { RunNumber = "REC-2", Status = "Running" } };
        foreach (var run in runs)
        {
            db.Add(run); await db.SaveChangesAsync();
            await new AccessReconciliationEngine(db).ExecuteAsync(run, null, null, null, default);
        }
        Assert.Single(await db.AccessDeviationCases.ToArrayAsync()); Assert.Single(await db.AccessDeviations.ToArrayAsync());
        var query = new SATAxis.Infrastructure.Operations.AccessDeviationQueryService(db,
            new SATAxis.Infrastructure.Operations.AccessCatalogPublicBoundaryService(db));
        var history = await query.GetPageAsync(new() { View = "history" });
        Assert.Equal(2, history.Total);
        Assert.Equal(runs.Select(x => x.PublicId).Order(), history.Items.Select(x => x.AccessReconciliationRunId!.Value).Order());
    }

    private static async Task<PhysicalRoleModel> CreatePhysicalRoleModelAsync(
        SataxisDbContext db,
        string targetScope
    )
    {
        var person = new Person
        {
            EmployeeNumber = "100",
            FirstName = "Ana",
            LastName = "Prueba",
            EmploymentStatus = "Active"
        };
        var platform = new TechnicalPlatform { Code = "PLT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(person, platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CON",
            Name = "Conexión técnica",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON",
            Name = "Conector",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        var resource = new TechnicalAccessResource
        {
            Code = "RES-PARENT",
            TechnicalConnectionId = technicalConnection.Id,
            BusinessApplicationId = application.Id,
            ExternalReference = "PARENT"
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "ana.prueba",
            Status = "Active"
        };
        db.AddRange(connector, resource, account);
        await db.SaveChangesAsync();
        var applicationConnector = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        var accountTechnicalConnection = new AccountTechnicalConnection
        { ConnectorId = connector.Id,
            AccountId = account.Id,
            TechnicalConnectionId = technicalConnection.Id,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        };
        db.AddRange(applicationConnector, accountTechnicalConnection);
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            Code = "PARENT",
            Name = "Rol Padre",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = targetScope,
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Active"
        };
        db.Add(role);
        await db.SaveChangesAsync();
        return new PhysicalRoleModel(person, platform, application, connector, account, applicationConnector, accountTechnicalConnection, role);
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"access-reconciliation-roles-{Guid.NewGuid():N}")
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed record PhysicalRoleModel(
        Person Person,
        TechnicalPlatform Platform,
        BusinessApplication Application,
        Connector Connector,
        Account Account,
        BusinessApplicationConnector ApplicationConnector,
        AccountTechnicalConnection AccountTechnicalConnection,
        TechnicalRole Role
    );
}

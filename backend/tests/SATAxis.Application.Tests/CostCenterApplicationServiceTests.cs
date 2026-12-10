using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CostCenterApplicationServiceTests
{
    [Fact]
    public async Task GetAsync_WhenNotFound_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);

        var response = await service.GetAsync(Guid.NewGuid());

        Assert.Equal(UseCaseHttpStatus.NotFound, response.Status);
    }

    [Fact]
    public async Task GetAsync_WhenHasNoPersons_ReturnsEmptyPersonsList()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var costCenter = await SeedCostCenterAsync(db, company.Id);
        var service = CreateService(db);

        var response = await service.GetAsync(costCenter.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.NotNull(dto.Persons);
        Assert.Empty(dto.Persons);
    }

    [Fact]
    public async Task GetAsync_WhenHasPersons_ReturnsOrderedActivePersons()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var costCenter = await SeedCostCenterAsync(db, company.Id);

        var person1 = await SeedPersonAsync(db, company.Id, "B-Emp", "Carlos", "Zapata", costCenter.Id);
        var person2 = await SeedPersonAsync(db, company.Id, "A-Emp", "Ana", "Alvarez", costCenter.Id);
        var deletedPerson = await SeedPersonAsync(db, company.Id, "D-Emp", "David", "Alvarez", costCenter.Id, isDeleted: true);

        var service = CreateService(db);

        var response = await service.GetAsync(costCenter.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.NotNull(dto.Persons);
        Assert.Equal(2, dto.Persons.Count);
        Assert.Equal(person2.PublicId, dto.Persons[0].Id);
        Assert.Equal(person1.PublicId, dto.Persons[1].Id);
        Assert.DoesNotContain(dto.Persons, p => p.Id == deletedPerson.PublicId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CreateAsync_WithoutPersonIds_CreatesCenterWithEmptyPersons()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var service = await CreateLocalServiceAsync(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-01",
            Name: "Centro Uno",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: null
        );

        var response = await service.CreateLocalAsync(request, Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Equal("CC-01", dto.Code);
        Assert.NotNull(dto.Persons);
        Assert.Empty(dto.Persons);

        var stored = await db.CostCenters.SingleAsync(x => x.Code == "CC-01");
        Assert.Equal(company.Id, stored.CompanyId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CreateAsync_WithoutCompany_AllowsPersonAssignment()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var personCompany = await SeedCompanyAsync(db);
        var person = await SeedPersonAsync(db, personCompany.Id, "E-NO-COMP", "Persona", "Disponible");
        var service = await CreateLocalServiceAsync(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-NO-COMP",
            Name: "Centro sin Empresa",
            CompanyId: null,
            Status: "Active",
            PersonIds: new[] { person.PublicId }
        );

        var response = await service.CreateLocalAsync(request, Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Single(dto.Persons!);

        var storedCenter = await db.CostCenters.SingleAsync(x => x.Code == "CC-NO-COMP");
        Assert.Null(storedCenter.CompanyId);

        var storedPerson = await db.Persons.SingleAsync(x => x.Id == person.Id);
        Assert.Equal(storedCenter.Id, storedPerson.CostCenterId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CreateAsync_WithValidPersons_AssignsPersonsAndReturnsThem()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var person1 = await SeedPersonAsync(db, company.Id, "E-101", "Lucia", "Gomez");
        var person2 = await SeedPersonAsync(db, company.Id, "E-102", "Martin", "Perez");
        var service = await CreateLocalServiceAsync(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-DEV",
            Name: "Desarrollo",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: new[] { person1.PublicId, person2.PublicId }
        );

        var response = await service.CreateLocalAsync(request, Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Equal(2, dto.Persons!.Count);

        var center = await db.CostCenters.SingleAsync(x => x.Code == "CC-DEV");
        var assignedPersons = await db.Persons.Where(x => x.CostCenterId == center.Id).ToListAsync();
        Assert.Equal(2, assignedPersons.Count);
    }

    [Fact]
    public async Task CreateAsync_WhenPersonBelongsToOtherCompany_ReturnsConflict()
    {
        await using var db = CreateDatabase();
        var company1 = await SeedCompanyAsync(db, "COMP-1");
        var company2 = await SeedCompanyAsync(db, "COMP-2");
        var personOfOtherCompany = await SeedPersonAsync(db, company2.Id, "E-EXT", "Ext", "User");
        var service = CreateService(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-COMP1",
            Name: "Centro Comp1",
            CompanyId: company1.PublicId,
            Status: "Active",
            PersonIds: new[] { personOfOtherCompany.PublicId }
        );

        var response = await service.CreateAsync(request);

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Contains("pertenece a otra Empresa", response.Value?.ToString());
        Assert.Empty(await db.CostCenters.Where(x => x.Code == "CC-COMP1").ToListAsync());
    }

    [Fact]
    public async Task CreateAsync_WhenPersonAlreadyAssignedToOtherCenter_RejectsWithCenterNameAndCode()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var existingCenter = await SeedCostCenterAsync(db, company.Id, "CC-ORIG", "Operaciones");
        var person = await SeedPersonAsync(db, company.Id, "E-OCC", "Juan", "Perez", existingCenter.Id);
        var service = CreateService(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-NEW",
            Name: "Nuevo Centro",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: new[] { person.PublicId }
        );

        var response = await service.CreateAsync(request);

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        var message = response.Value?.ToString();
        Assert.Contains("ya está asignada al centro de costo 'Operaciones' (CC-ORIG)", message);

        var unchangedPerson = await db.Persons.SingleAsync(x => x.Id == person.Id);
        Assert.Equal(existingCenter.Id, unchangedPerson.CostCenterId);
    }

    [Fact]
    public async Task CreateAsync_WhenPersonIdsContainDuplicates_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var person = await SeedPersonAsync(db, company.Id, "E-DUP", "Persona", "Duplicada");
        var service = CreateService(db);

        var request = new SaveCostCenterRequest(
            Code: "CC-DUP",
            Name: "Centro Duplicado",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: new[] { person.PublicId, person.PublicId }
        );

        var response = await service.CreateAsync(request);

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Contains("elementos duplicados", response.Value?.ToString());
        Assert.Empty(await db.CostCenters.Where(x => x.Code == "CC-DUP").ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UpdateAsync_WhenExistingPersonRemainsSelected_PreservesRelation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-EDIT", "Centro Edit");
        var person = await SeedPersonAsync(db, company.Id, "E-PRE", "Maria", "Lopez", center.Id);
        var service = await CreateLocalServiceAsync(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-EDIT",
            Name: "Centro Edit Renombrado",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: new[] { person.PublicId }
        ));

        var response = await service.UpdateLocalAsync(center.PublicId, request, FullUpdateIntent(), Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Equal("Centro Edit Renombrado", dto.Name);
        Assert.Single(dto.Persons!);

        var storedPerson = await db.Persons.SingleAsync(x => x.Id == person.Id);
        Assert.Equal(center.Id, storedPerson.CostCenterId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UpdateAsync_WhenPersonIdsIsEmpty_UnassignsAllPersons()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-EMPTY", "Centro Limpieza");
        var person1 = await SeedPersonAsync(db, company.Id, "E-1", "P1", "Ap1", center.Id);
        var person2 = await SeedPersonAsync(db, company.Id, "E-2", "P2", "Ap2", center.Id);
        var service = await CreateLocalServiceAsync(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-EMPTY",
            Name: "Centro Limpieza",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: Array.Empty<Guid>()
        ));

        var response = await service.UpdateLocalAsync(center.PublicId, request, FullUpdateIntent(), Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Empty(dto.Persons!);

        var remainingAssigned = await db.Persons.Where(x => x.CostCenterId == center.Id).ToListAsync();
        Assert.Empty(remainingAssigned);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UpdateAsync_AddingAndRemovingPersons_UpdatesOnlyDifferences()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-SYNC", "Centro Sinc");
        var personToKeep = await SeedPersonAsync(db, company.Id, "E-KEEP", "Keep", "User", center.Id);
        var personToRemove = await SeedPersonAsync(db, company.Id, "E-REM", "Remove", "User", center.Id);
        var personToAdd = await SeedPersonAsync(db, company.Id, "E-ADD", "Add", "User", null);
        var service = await CreateLocalServiceAsync(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-SYNC",
            Name: "Centro Sinc",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: new[] { personToKeep.PublicId, personToAdd.PublicId }
        ));

        var response = await service.UpdateLocalAsync(center.PublicId, request, FullUpdateIntent(), Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Equal(2, dto.Persons!.Count);
        Assert.Contains(dto.Persons, p => p.Id == personToKeep.PublicId);
        Assert.Contains(dto.Persons, p => p.Id == personToAdd.PublicId);
        Assert.DoesNotContain(dto.Persons, p => p.Id == personToRemove.PublicId);

        db.ChangeTracker.Clear();
        var storedKeep = await db.Persons.SingleAsync(x => x.Id == personToKeep.Id);
        var storedRemove = await db.Persons.SingleAsync(x => x.Id == personToRemove.Id);
        var storedAdd = await db.Persons.SingleAsync(x => x.Id == personToAdd.Id);

        Assert.Equal(center.Id, storedKeep.CostCenterId);
        Assert.Null(storedRemove.CostCenterId);
        Assert.Equal(center.Id, storedAdd.CostCenterId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UpdateAsync_DeactivatingCenterWhileUnassigningAllPersons_Succeeds()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-INACT", "Centro Desactivar");
        var activePerson = await SeedPersonAsync(db, company.Id, "E-ACT", "Activo", "User", center.Id);
        var service = await CreateLocalServiceAsync(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-INACT",
            Name: "Centro Desactivar",
            CompanyId: company.PublicId,
            Status: "Inactive",
            PersonIds: Array.Empty<Guid>()
        ));

        var response = await service.UpdateLocalAsync(center.PublicId, request, FullUpdateIntent(), Guid.NewGuid(), default);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var dto = Assert.IsType<CostCenterResponse>(response.Value);
        Assert.Equal("Inactive", dto.Status);
        Assert.Empty(dto.Persons!);

        var stored = await db.CostCenters.SingleAsync(x => x.Id == center.Id);
        Assert.Equal("Inactive", stored.Status);
    }

    [Fact]
    public async Task UpdateAsync_DeactivatingCenterWithActivePersonsRemaining_ReturnsConflict()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-INACT2", "Centro Inactivo");
        var activePerson = await SeedPersonAsync(db, company.Id, "E-ACT2", "Activo", "User", center.Id);
        var service = CreateService(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-INACT2",
            Name: "Centro Inactivo",
            CompanyId: company.PublicId,
            Status: "Inactive",
            PersonIds: new[] { activePerson.PublicId }
        ));

        var response = await service.UpdateAsync(center.PublicId, request, FullUpdateIntent());

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Contains("No se puede desactivar el centro de costo mientras existan Identidades activas relacionadas.", response.Value?.ToString());
    }

    [Fact]
    public async Task UpdateAsync_WhenCostCenterHasPendingDeletionAndPersonIdsIsNull_ReturnsConflict()
    {
        await using var db = CreateDatabase();
        var company = await SeedCompanyAsync(db);
        var center = await SeedCostCenterAsync(db, company.Id, "CC-PEND", "Centro Pendiente");

        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            EntityType = ModelActionExecutionPolicies.CostCenterEntityType,
            OperationType = ExecutionOperationTypes.Delete,
            EntityId = center.Id,
            Status = ExecutionQueueStatuses.Queued
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var request = CreateUpdateRequest(center, new SaveCostCenterRequest(
            Code: "CC-PEND",
            Name: "Centro Intentando Renombrar",
            CompanyId: company.PublicId,
            Status: "Active",
            PersonIds: Array.Empty<Guid>()
        ));

        var response = await service.UpdateAsync(center.PublicId, request, FullUpdateIntent());

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Contains("El Centro de Costo tiene un cambio pendiente; espere su resolución.", response.Value?.ToString());
    }

    [Fact]
    public void CostCenterResponse_WhenPersonsIsNull_OmitsPropertyInJson()
    {
        var response = new CostCenterResponse(
            Id: Guid.NewGuid(),
            Code: "CC-JSON",
            Name: "JSON Test",
            CompanyId: Guid.NewGuid(),
            Status: "Active",
            CreatedAt: DateTimeOffset.UtcNow,
            CreatedBy: null,
            UpdatedAt: null,
            UpdatedBy: null,
            DeletedAt: null,
            DeletedBy: null,
            IsDeleted: false,
            DeletionPending: false,
            DeletionTaskId: null,
            GovernedOperations: Array.Empty<GovernedOperationSummaryDto>(),
            RowVersion: Array.Empty<byte>(),
            Persons: null
        );

        var json = JsonSerializer.Serialize(response);

        Assert.DoesNotContain("\"persons\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CostCenterResponse_WhenPersonsIsEmpty_IncludesEmptyArrayInJson()
    {
        var response = new CostCenterResponse(
            Id: Guid.NewGuid(),
            Code: "CC-JSON2",
            Name: "JSON Test 2",
            CompanyId: Guid.NewGuid(),
            Status: "Active",
            CreatedAt: DateTimeOffset.UtcNow,
            CreatedBy: null,
            UpdatedAt: null,
            UpdatedBy: null,
            DeletedAt: null,
            DeletedBy: null,
            IsDeleted: false,
            DeletionPending: false,
            DeletionTaskId: null,
            GovernedOperations: Array.Empty<GovernedOperationSummaryDto>(),
            RowVersion: Array.Empty<byte>(),
            Persons: Array.Empty<PersonSummaryResponse>()
        );

        var json = JsonSerializer.Serialize(response);

        Assert.Contains("\"persons\":[]", json, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<CostCenterApplicationService> CreateLocalServiceAsync(SataxisDbContext db)
    {
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var boundary = new RelationshipPublicBoundaryService(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, tasks);
        return new CostCenterApplicationService(db, boundary, lifecycle, audit, tasks);
    }

    private static CostCenterApplicationService CreateService(SataxisDbContext db)
    {
        var boundary = new RelationshipPublicBoundaryService(db);
        var audit = new NoOpAuditWriter();
        var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, null!);
        return new CostCenterApplicationService(db, boundary, lifecycle, audit);
    }

    private static PutCostCenterRequest CreateUpdateRequest(
        CostCenter center,
        SaveCostCenterRequest request)
    {
        return new PutCostCenterRequest
        {
            Code = request.Code,
            Name = request.Name,
            CompanyId = request.CompanyId,
            Status = request.Status,
            PersonIds = request.PersonIds?.ToArray() ?? Array.Empty<Guid>(),
            RowVersion = center.RowVersion.ToArray()
        };
    }

    private static UpdateIntent FullUpdateIntent()
    {
        var properties = new[] { "code", "name", "companyId", "status", "personIds" };
        return new UpdateIntent(properties, properties);
    }

    private static async Task<Company> SeedCompanyAsync(SataxisDbContext db, string code = "COMP-TEST")
    {
        var company = new Company
        {
            PublicId = Guid.NewGuid(),
            Code = code,
            Name = "Empresa de Prueba " + code,
            LegalName = "Empresa Legal " + code
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    private static async Task<CostCenter> SeedCostCenterAsync(SataxisDbContext db, long companyId, string code = "CC-TEST", string name = "Centro Prueba")
    {
        var center = new CostCenter
        {
            PublicId = Guid.NewGuid(),
            Code = code,
            Name = name,
            CompanyId = companyId,
            Status = "Active",
            RowVersion = Enumerable.Repeat((byte)1, 8).ToArray()
        };
        db.CostCenters.Add(center);
        await db.SaveChangesAsync();
        return center;
    }

    private static async Task<Person> SeedPersonAsync(
        SataxisDbContext db,
        long companyId,
        string employeeNumber,
        string firstName,
        string lastName,
        long? costCenterId = null,
        bool isDeleted = false)
    {
        var person = new Person
        {
            PublicId = Guid.NewGuid(),
            EmployeeNumber = employeeNumber,
            FirstName = firstName,
            LastName = lastName,
            Email = $"{firstName.ToLowerInvariant()}@empresa.com",
            CompanyId = companyId,
            CostCenterId = costCenterId,
            EmploymentStatus = "Active",
            IsDeleted = isDeleted
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        return person;
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("costcenter-appservice-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
                     ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate })
            db.Add(new ActionGovernancePolicy { Code = "CC_" + operation, Name = "Política inmediata de prueba", EntityType = nameof(CostCenter),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        db.SaveChanges();
        return db;
    }

    private sealed class NoOpAuditWriter : IAuditWriter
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
}

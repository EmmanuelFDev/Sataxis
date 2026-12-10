using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationUniquenessSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string DuplicateCode = "Ya existe una Aplicación con ese código.";
    private const string DuplicateIdentifier =
        "El identificador externo ya está utilizado por otra Aplicación en este Conector. Ingrese un valor diferente.";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DuplicateApplicationCodesReturnBadRequestAndDeletedCodesCanBeReused()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        await StartAsync(fixture);
        using var created = await fixture.Client.PostAsJsonAsync("/api/applications", Profile("VENTAS"), Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var duplicate = await fixture.Client.PostAsJsonAsync("/api/applications", Profile(" VENTAS "), Json);
        await AssertBadRequestAsync(duplicate, DuplicateCode);
        using var combinedDuplicate = await fixture.Client.PostAsJsonAsync("/api/applications/definition", Definition("VENTAS"), Json);
        await AssertBadRequestAsync(combinedDuplicate, DuplicateCode);
        using var second = await fixture.Client.PostAsJsonAsync("/api/applications/definition", Definition("COMPRAS"), Json);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await ApplyPendingDefinitionsAsync(fixture);

        await using var db = fixture.CreateContext();
        var original = await db.BusinessApplications.SingleAsync(x => x.Code == "VENTAS");
        var other = await db.BusinessApplications.SingleAsync(x => x.Code == "COMPRAS");
        var edit = new PutBusinessApplicationRequest {
            Code = "VENTAS", Name = "No debe guardarse", Description = other.Description, Criticality = other.Criticality,
            Status = other.Status, CertificationFrequency = other.CertificationFrequency, BusinessProcessIds = [],
            FunctionalOwnerPersonId = null, TechnicalOwnerPersonId = null, RowVersion = other.RowVersion
        };
        using var update = await fixture.Client.PutAsJsonAsync($"/api/applications/{other.PublicId}", edit, Json);
        await AssertBadRequestAsync(update, DuplicateCode);
        using var same = await fixture.Client.PutAsJsonAsync($"/api/applications/{other.PublicId}", PutBusinessApplicationRequest.From(other), Json);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);

        original.Status = "Inactive";
        await db.SaveChangesAsync();
        using var inactiveDuplicate = await fixture.Client.PostAsJsonAsync("/api/applications", Profile("VENTAS"), Json);
        await AssertBadRequestAsync(inactiveDuplicate, DuplicateCode);
        original.IsDeleted = true;
        original.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var replacement = await fixture.Client.PostAsJsonAsync("/api/applications", Profile("VENTAS"), Json);
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);

        await using var check = fixture.CreateContext();
        var history = await check.BusinessApplications.IgnoreQueryFilters().Where(x => x.Code == "VENTAS").ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal(original.PublicId, Assert.Single(history.Where(x => x.IsDeleted)).PublicId);
        var current = Assert.Single(history.Where(x => !x.IsDeleted));
        Assert.NotEqual(original.Id, current.Id);
        Assert.NotEqual(original.PublicId, current.PublicId);
        Assert.Equal("COMPRAS", (await check.BusinessApplications.SingleAsync(x => x.Id == other.Id)).Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentifiersRejectDuplicatesPerConnectorAndRollBackTheWholeDefinition()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var (connector, otherConnector, first, second) = await SeedAsync(fixture);
        await StartAsync(fixture);
        using var configured = await ConfigureAsync(fixture, first, connector, "00012");
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        using var same = await ConfigureAsync(fixture, first, connector, "+0012");
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        using var duplicate = await ConfigureAsync(fixture, second, connector, " 12 ", "No debe guardarse");
        await AssertBadRequestAsync(duplicate, DuplicateIdentifier);
        var newDefinition = Definition("NUEVA") with {
            Application = Profile("NUEVA") with { ConnectorIds = [connector] },
            ConnectorConfigurations = [new(connector, "12", null)]
        };
        using var duplicateCreate = await fixture.Client.PostAsJsonAsync("/api/applications/definition", newDefinition, Json);
        await AssertBadRequestAsync(duplicateCreate, DuplicateIdentifier);
        await using (var check = fixture.CreateContext())
        {
            Assert.False(await check.BusinessApplications.AnyAsync(x => x.Code == "NUEVA"));
            Assert.Equal("APP-2", (await check.BusinessApplications.SingleAsync(x => x.PublicId == second)).Name);
            Assert.Equal("", await check.BusinessApplicationConnectors.Where(x => x.BusinessApplication.PublicId == second
                && x.Connector.PublicId == connector).Select(x => x.ExternalApplicationIdentifier).SingleAsync());
            Assert.Equal(3, await check.BusinessApplicationConnectors.CountAsync());
        }
        using var distinctConnector = await ConfigureAsync(fixture, second, otherConnector, "12");
        Assert.Equal(HttpStatusCode.OK, distinctConnector.StatusCode);
        await using (var seed = fixture.CreateContext())
        {
            var inactive = await seed.BusinessApplications.SingleAsync(x => x.PublicId == first);
            inactive.Status = "Inactive";
            await seed.SaveChangesAsync();
        }
        using var inactiveDuplicate = await ConfigureAsync(fixture, second, connector, "12");
        await AssertBadRequestAsync(inactiveDuplicate, DuplicateIdentifier);
        await using (var seed = fixture.CreateContext())
        {
            var retired = await seed.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplication.PublicId == first);
            retired.IsDeleted = true;
            retired.DeletedAt = DateTimeOffset.UtcNow;
            await seed.SaveChangesAsync();
        }
        using var reused = await ConfigureAsync(fixture, second, connector, "12");
        Assert.Equal(HttpStatusCode.OK, reused.StatusCode);
        await using var final = fixture.CreateContext();
        Assert.Equal(2, await final.BusinessApplicationConnectors.CountAsync(x => x.ExternalApplicationIdentifier == "12"));
        Assert.Equal("12", await final.BusinessApplicationConnectors.IgnoreQueryFilters().Where(x => x.IsDeleted)
            .Select(x => x.ExternalApplicationIdentifier).SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TextIdentifiersKeepLeadingZerosAndOrdinalComparison()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var (connector, _, first, second) = await SeedAsync(fixture, "Text");
        await StartAsync(fixture);
        using var firstValue = await ConfigureAsync(fixture, first, connector, "0012");
        using var secondValue = await ConfigureAsync(fixture, second, connector, "12");
        Assert.Equal(HttpStatusCode.OK, firstValue.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondValue.StatusCode);
        using var duplicate = await ConfigureAsync(fixture, second, connector, "0012");
        await AssertBadRequestAsync(duplicate, DuplicateIdentifier);
        using var upper = await ConfigureAsync(fixture, first, connector, "VENTAS");
        using var lower = await ConfigureAsync(fixture, second, connector, "ventas");
        Assert.Equal(HttpStatusCode.OK, upper.StatusCode);
        Assert.Equal(HttpStatusCode.OK, lower.StatusCode);
        using var repeatedUpper = await ConfigureAsync(fixture, second, connector, " VENTAS ");
        await AssertBadRequestAsync(repeatedUpper, DuplicateIdentifier);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DatabaseConstraintRejectsDuplicateIdentifiersWithoutTheService()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var (connector, _, first, second) = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var link = await db.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplication.PublicId == first);
            link.ExternalApplicationIdentifier = "77";
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var duplicate = await db.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplication.PublicId == second
                && x.Connector.PublicId == connector);
            duplicate.ExternalApplicationIdentifier = "77";
            var error = await Record.ExceptionAsync(() => db.SaveChangesAsync());
            Assert.NotNull(error);
            Assert.True(error.GetBaseException() is SqlException { Number: 2601 or 2627 });
        }
        await using var check = fixture.CreateContext();
        Assert.Equal(1, await check.BusinessApplicationConnectors.CountAsync(x => x.ExternalApplicationIdentifier == "77"));
        Assert.Equal(2, await check.BusinessApplicationConnectors.CountAsync(x => x.ExternalApplicationIdentifier == ""));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentApplicationCodesReturnOneSuccessAndOneValidationError()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        await StartAsync(fixture);
        var first = fixture.Client.PostAsJsonAsync("/api/applications", Profile("VENTAS"), Json);
        var second = fixture.Client.PostAsJsonAsync("/api/applications", Profile("VENTAS"), Json);
        var responses = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.Created));
            await AssertBadRequestAsync(Assert.Single(responses.Where(x => x.StatusCode != HttpStatusCode.Created)), DuplicateCode);
        }
        finally { foreach (var response in responses) response.Dispose(); }
        await using var check = fixture.CreateContext();
        Assert.Single(await check.BusinessApplications.Where(x => x.Code == "VENTAS").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentIdentifiersReserveOnlyOneDefinitionBeforeWorkerDispatch()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var (connector, _, firstApplication, secondApplication) = await SeedAsync(fixture);
        await StartAsync(fixture);
        var first = SubmitAsync(fixture, firstApplication, connector, "77");
        var second = SubmitAsync(fixture, secondApplication, connector, "077");
        var responses = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.OK));
            Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.Conflict));
            await using var pending = fixture.CreateContext();
            Assert.Single(await pending.ExecutionQueueItems.Where(x => x.EntityType == nameof(BusinessApplication)).ToArrayAsync());
            Assert.All(await pending.BusinessApplicationConnectors.ToArrayAsync(), link => Assert.Empty(link.ExternalApplicationIdentifier));
            await ApplyPendingDefinitionsAsync(fixture);
        }
        finally { foreach (var response in responses) response.Dispose(); }
        await using var check = fixture.CreateContext();
        var values = await check.BusinessApplicationConnectors.Where(x => x.Connector.PublicId == connector)
            .Select(x => x.ExternalApplicationIdentifier).ToArrayAsync();
        Assert.Equal(1, values.Count(x => x == "77"));
        Assert.Equal(1, values.Count(x => x == ""));
        Assert.Equal(2, await check.BusinessApplications.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingIdentifierAllowsTheSameNumberOnAnotherConnector()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var (connector, otherConnector, first, second) = await SeedAsync(fixture);
        await StartAsync(fixture);
        using var firstEdit = await SubmitAsync(fixture, first, connector, "00012");
        Assert.Equal(HttpStatusCode.OK, firstEdit.StatusCode);
        using var collision = await SubmitAsync(fixture, second, connector, "+12");
        Assert.Equal(HttpStatusCode.Conflict, collision.StatusCode);
        using var separate = await SubmitAsync(fixture, second, otherConnector, "12");
        Assert.Equal(HttpStatusCode.OK, separate.StatusCode);
        await using var db = fixture.CreateContext();
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(BusinessApplication)));
    }

    private static SaveBusinessApplicationRequest Profile(string code) => new(code, code.Trim(), "", "Medium",
        null, null, "Active", "OnDemand", [], []);

    private static SaveBusinessApplicationDefinitionRequest Definition(string code) => new(Profile(code), null, [], [], null,
        ConnectorConfigurations: []);

    private static PartialUpdateSqlFixture Fixture() => new() {
        ApplyPublicIdentifierResponseFilter = true,
        ConfigureServices = services => services.AddScoped<IBusinessApplicationDefinitionService>(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
            var population = new AccessImpactPopulationQuery(db);
            return new BusinessApplicationDefinitionService(db, new BusinessApplicationManagementService(db, audit, tasks, population),
                new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population),
                new TechnicalCatalogLifecycleService(db, audit, tasks, population));
        })
    };

    private static async Task StartAsync(PartialUpdateSqlFixture fixture, params IInterceptor[] interceptors)
    {
        await using (var policies = fixture.CreateContext()) await ApplicationModelSqlTestPolicies.UseImmediateAsync(policies);
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
            var population = new AccessImpactPopulationQuery(db);
            return new BusinessApplicationsController(null!, null!, new BusinessApplicationManagementService(db, audit, tasks, population), null!,
                new TechnicalCatalogLifecycleService(db, audit, tasks, population));
        }, interceptors);
        fixture.SetRole(PartialUpdateSqlFixture.CurrentUser().Roles.Single());
    }

    private static async Task<(Guid Connector, Guid OtherConnector, Guid First, Guid Second)> SeedAsync(
        PartialUpdateSqlFixture fixture, string identifierType = "Int32")
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        Connector Connector(string code) => new() {
            Code = code, Name = code, TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] {
                new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                    Schema = "dbo", Table = "Accesos", AccountColumn = "UserID", AccessColumn = "RolID", ApplicationColumn = "SisID",
                    ApplicationIdentifierType = identifierType }
            } }, Json)
        };
        var firstConnector = Connector("SQL-1"); var secondConnector = Connector("SQL-2");
        var first = new BusinessApplication { Code = "APP-1", Name = "APP-1" };
        var second = new BusinessApplication { Code = "APP-2", Name = "APP-2" };
        db.AddRange(firstConnector, secondConnector, first, second); await db.SaveChangesAsync();
        db.AddRange(new BusinessApplicationConnector { BusinessApplicationId = first.Id, ConnectorId = firstConnector.Id },
            new BusinessApplicationConnector { BusinessApplicationId = second.Id, ConnectorId = firstConnector.Id },
            new BusinessApplicationConnector { BusinessApplicationId = second.Id, ConnectorId = secondConnector.Id });
        await db.SaveChangesAsync();
        return (firstConnector.PublicId, secondConnector.PublicId, first.PublicId, second.PublicId);
    }

    private static async Task<HttpResponseMessage> ConfigureAsync(PartialUpdateSqlFixture fixture, Guid applicationId,
        Guid connectorId, string value, string? name = null)
    {
        var response = await SubmitAsync(fixture, applicationId, connectorId, value, name);
        if (response.IsSuccessStatusCode) await ApplyPendingDefinitionsAsync(fixture);
        return response;
    }

    private static async Task ApplyPendingDefinitionsAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var ids = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityType == nameof(BusinessApplication)
            && x.Status != ExecutionQueueStatuses.Completed).Select(x => x.Id).ToArrayAsync();
        foreach (var id in ids)
        {
            var job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id);
            Assert.Equal(ExecutionQueueStatuses.Paused, job.Status);
            job.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var management = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db),
                new AccessChangeTaskApplicationService(db, new SATAxis.Worker.WorkerCurrentSysUserService()), new AccessImpactPopulationQuery(db));
            await management.PrepareModelPopulationAsync(id);
            await new SoDActivationGuard(db).ExecuteAsync(id, ct => management.ApplyDefinitionModelAsync(id, ct));
            db.ChangeTracker.Clear();
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == id)).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }

    private static async Task<HttpResponseMessage> SubmitAsync(PartialUpdateSqlFixture fixture, Guid applicationId,
        Guid connectorId, string value, string? name = null)
    {
        await using var read = fixture.CreateContext();
        var application = await read.BusinessApplications.SingleAsync(x => x.PublicId == applicationId);
        var link = await read.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplicationId == application.Id
            && x.Connector.PublicId == connectorId);
        var request = new PutBusinessApplicationDefinitionRequest {
            Code = application.Code, Name = name ?? application.Name, Description = application.Description,
            Criticality = application.Criticality, Status = application.Status, CertificationFrequency = application.CertificationFrequency,
            FunctionalOwnerPersonId = null, TechnicalOwnerPersonId = null, BusinessProcessIds = [], ConnectorIds = null,
            RowVersion = application.RowVersion, Permissions = [], Roles = [], OperationReason = null, OriginalConnectorIds = null,
            ConnectorConfigurations = [new(connectorId, value, Convert.ToBase64String(link.RowVersion))]
        };
        return await fixture.Client.PutAsJsonAsync($"/api/applications/{applicationId}/definition", request, Json);
    }

    private static async Task AssertBadRequestAsync(HttpResponseMessage response, string expectedMessage)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expectedMessage, error.GetProperty("error").GetString());
        Assert.Equal(400, error.GetProperty("status").GetInt32());
    }

}

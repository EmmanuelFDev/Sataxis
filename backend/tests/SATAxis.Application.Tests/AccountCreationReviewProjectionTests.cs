using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class AccountCreationReviewProjectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReviewShowsAccountAndExactDestinationsWithoutTheInternalPlan(bool reuse)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var person = new Person { EmployeeNumber = "REV-192", FirstName = "Persona", LastName = "Prueba" };
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL Server" };
        var application = new BusinessApplication { Code = "COMERCIAL", Name = "Gestión Comercial" };
        db.AddRange(person, platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL-COMERCIAL", Name = "Base Comercial", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR-COMERCIAL", Name = "Conector Comercial", TechnicalConnectionId = connection.Id };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta192" };
        db.AddRange(connector, account); await db.SaveChangesAsync();
        var proposed = JsonSerializer.SerializeToElement(new
        {
            PersonId = person.PublicId, PersonRowVersion = "VERSION_INTERNA",
            Scope = new[] { new { ApplicationId = application.PublicId, ConnectorId = connector.PublicId, PlatformId = platform.PublicId } },
            Request = new { Decisions = new[] { new { ConnectorId = connector.PublicId, Action = reuse ? "UseExisting" : "Create", AccountId = reuse ? account.PublicId : (Guid?)null } } },
            Plan = new { Accounts = new[] { new { Username = "cuenta192", Domain = "BANCO", IsPrivileged = false, Notes = "Preparación de prueba",
                PersonInternalId = 999, InternalData = "CONTENIDO_NO_PUBLICABLE" } }, IsMainAccount = true },
        });
        var names = await ChangeReferenceNames.Empty.CaptureMissingAsync(new EfApplicationDataSession(db), ChangeReferenceNames.ReferencesIn(proposed), default);
        var changes = await ModelChangeReviewProjection.ReadExecutionAsync(db,
            new ExecutionQueueItem { EntityType = nameof(Person), OperationType = reuse ? "UpdateConnectors" : "Create" },
            default, proposed, ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant, default, null, names, default);
        Assert.Contains(changes, item => item.Field == "Cuenta receptora · Nombre" && item.After == "cuenta192");
        Assert.Contains(changes, item => item.Field == "Cuenta receptora · Dominio / ámbito" && item.After == "BANCO");
        Assert.Contains(changes, item => item.Field == "Destino · Aplicación" && item.After.Contains("Gestión Comercial"));
        Assert.Contains(changes, item => item.Field == "Destino · Conector" && item.After.Contains("Conector Comercial"));
        Assert.Contains(changes, item => item.Field == "Destino · Conexión Técnica" && item.After == "Base Comercial");
        Assert.Contains(changes, item => item.Field == "Destino · Plataforma Técnica" && item.After == "SQL Server");
        Assert.Contains(changes, item => item.Field == "Destino · Resolución"
            && item.After == (reuse ? "Reutilizar Cuenta existente" : "Crear Cuenta lógica"));
        var output = JsonSerializer.Serialize(changes);
        Assert.DoesNotContain("VERSION_INTERNA", output);
        Assert.DoesNotContain("CONTENIDO_NO_PUBLICABLE", output);
        Assert.DoesNotContain(changes, item => item.Field == "Otros datos");
    }
}

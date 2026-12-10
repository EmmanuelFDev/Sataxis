using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

internal static class CertificationDraftTestData
{
    internal static CertificationScopeDefinition Scope() => new("OrganizationalToTechnical", new(true, []), new(true, []));

    internal static CertificationWorkbenchApplicationService Service(SataxisDbContext db, IAuditWriter? audit = null)
        => new(new EfApplicationDataSession(db), null!, new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser()),
            new CertificationScopeResolver(db, null!), new EffectiveAccessCalculationService(db), PartialUpdateSqlFixture.CurrentUser(),
            audit ?? PartialUpdateSqlFixture.Audit(db));

    internal static async Task AddPermissionAsync(SataxisDbContext db)
    {
        var platform = new TechnicalPlatform { Code = "ED-PLAT", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "ED-APP", Name = "Aplicación de prueba" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "ED-CONN", Name = "Conexión de prueba", Type = TechnicalConnectionTypes.GenericRestApi, TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "ED-CAP", Name = "Conector de prueba", TechnicalConnectionId = connection.Id, ReadOnlyMode = true };
        db.Add(connector); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "ED-RES", TechnicalConnectionId = connection.Id};
        db.Add(resource); await db.SaveChangesAsync();
        db.Add(new TechnicalPermission { Code = "ED-PERM", Name = "Permiso de prueba", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id });
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
    }
}

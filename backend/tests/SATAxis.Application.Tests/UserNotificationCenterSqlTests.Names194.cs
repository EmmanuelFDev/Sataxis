using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Theory]
    [InlineData("ApprovalPending", "Aprobación requerida (nivel 2): Desactivar Cuenta — ana", "Aprobación requerida (nivel 2): Desactivar Cuenta — ana", "nivel 2")]
    [InlineData("AccessReasonPending", "Motivo requerido: Revocar acceso — ana", "Motivo requerido: Revocar acceso — ana", "Motivo requerido")]
    [InlineData("ConnectorFailure", "Falló la captura del Conector", "Captura de datos del Conector: finalizada con errores", "Captura de datos")]
    [InlineData("ConnectorFailure", "Falló la sincronización del Conector", "Sincronización de datos del Conector: finalizada con errores", "Sincronización de datos")]
    [InlineData("ConnectorRecovery", "Fallo de sincronización solucionado", "Sincronización de datos del Conector: recuperada", "Sincronización de datos")]
    [InlineData("AccessVerificationResult", "Verificación del cambio finalizada", "Verificación de acceso registrada", "Verificación de acceso registrada")]
    [InlineData("AccessExecutionResult", "Cambio de acceso ejecutado", "Ejecución de acceso registrada", "Ejecución de acceso registrada")]
    public async Task EventNames194AgreeAcrossListDetailSearchAndSortingWithoutRewritingHistoryOrDeliveringAgain(
        string kind, string stored, string presented, string search)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var occurrence = Occurrence("names-194"); occurrence.Kind = kind; occurrence.Title = stored;
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Destinatario original", default); await db.SaveChangesAsync();
        var copy = await db.UserNotifications.SingleAsync();
        copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await db.SaveChangesAsync();
        var version = copy.RowVersion.ToArray();
        var center = Center(db, user);
        var page = await center.ListAsync(new() { Archived = true, Search = search, SortBy = "title", PageSize = 10 }, false, default);
        Assert.Equal(presented, Assert.Single(page.Items).Title);
        Assert.Equal(presented, (await center.DetailAsync(copy.PublicId, default))!.Notification.Title);
        Assert.Equal(stored, (await db.NotificationOccurrences.AsNoTracking().SingleAsync()).Title);
        var retained = await db.UserNotifications.AsNoTracking().SingleAsync();
        Assert.True(retained.IsRead); Assert.True(retained.IsArchived); Assert.Equal(version, retained.RowVersion);
        Assert.Equal(user.Id, retained.RecipientSysUserId); Assert.Equal("Destinatario original", retained.ReceiptReason);
        Assert.Equal(1, await db.NotificationOccurrences.CountAsync()); Assert.Equal(1, await db.UserNotifications.CountAsync());
    }
}

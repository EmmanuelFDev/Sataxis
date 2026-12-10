using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeReviewProjection
{
    private static async Task<IReadOnlyList<NotificationChangeDto>> AccountCreationChangesAsync(
        SataxisDbContext db, ChangeReferenceNames names, JsonElement proposed, CancellationToken ct)
    {
        var changes = new List<NotificationChangeDto>();
        Add(names, "Identidad", "personId", default, Property(proposed, "PersonId"), changes);
        var plan = Property(proposed, "Plan");
        var accounts = Array(Property(plan, "Accounts")).ToArray();
        for (var index = 0; index < accounts.Length; index++)
        {
            var prefix = accounts.Length == 1 ? "Cuenta receptora" : $"Cuenta receptora {index + 1}";
            foreach (var (property, label) in new[]
                { ("Username", "Nombre"), ("Domain", "Dominio / ámbito"), ("IsPrivileged", "Privilegiada"), ("Notes", "Observaciones") })
                Add(names, Join(prefix, label), property, default, Property(accounts[index], property), changes);
        }
        Add(names, "Cuenta principal", "IsMainAccount", default, Property(plan, "IsMainAccount"), changes);

        var targets = Array(Property(proposed, "Scope")).ToArray();
        var connectorIds = targets.Select(target => Text(Property(target, "ConnectorId")))
            .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty).Distinct().ToArray();
        // La FK de Plataforma es obligatoria; EF resuelve la navegación en SQL, sin filtros globales.
        var connections = await db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Where(connector => connectorIds.Contains(connector.PublicId))
            .Select(connector => new { connector.PublicId, Connection = connector.TechnicalConnection.Name,
                Platform = connector.TechnicalConnection.TechnicalPlatform!.Name })
            .ToDictionaryAsync(connector => connector.PublicId, ct);
        var decisions = Array(Property(Property(proposed, "Request"), "Decisions")).ToArray();
        for (var index = 0; index < targets.Length; index++)
        {
            var target = targets[index];
            var prefix = targets.Length == 1 ? "Destino" : $"Destino {index + 1}";
            var connector = Property(target, "ConnectorId");
            Add(names, Join(prefix, "Aplicación"), "applicationId", default, Property(target, "ApplicationId"), changes);
            Add(names, Join(prefix, "Conector"), "connectorId", default, connector, changes);
            if (Guid.TryParse(Text(connector), out var connectorId) && connections.TryGetValue(connectorId, out var connection))
            {
                changes.Add(new(Join(prefix, "Conexión Técnica"), "", connection.Connection));
                changes.Add(new(Join(prefix, "Plataforma Técnica"), "", connection.Platform));
            }
            var decision = decisions.FirstOrDefault(item => Same(Property(item, "ConnectorId"), connector));
            var action = Text(Property(decision, "Action"));
            if (action is "Create" or "UseExisting")
                changes.Add(new(Join(prefix, "Resolución"), "",
                    action == "UseExisting" ? "Reutilizar Cuenta existente" : "Crear Cuenta lógica"));
            if (action == "UseExisting")
                Add(names, Join(prefix, "Cuenta existente"), "accountId", default, Property(decision, "AccountId"), changes);
        }
        return changes;
    }
}

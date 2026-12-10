using System.Text.Json;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationEventSummaryQuery
{
    private async Task<NotificationEventSummaryDto> ManualActionAsync(ModelNoticeInput item, string operation,
        string resource, NotificationResourceLinkDto? primary, JsonElement proposed, CancellationToken ct)
    {
        var facts = new List<NotificationEventFactDto>();
        var person = await PublicResourceAsync<Person>(proposed, "personId", ct);
        var account = await PublicResourceAsync<Account>(proposed, "accountId", ct);
        if (item.EntityType is nameof(AccessDeviation) or nameof(CertificationItem))
        {
            if (person is not null) resource = person.FullName;
            AddFact(facts, "Cuenta", Name(account));
            var access = (SATAxis.Domain.Common.PublicEntity?)await PublicResourceAsync<TechnicalRole>(proposed, "technicalRoleId", ct)
                ?? await PublicResourceAsync<TechnicalPermission>(proposed, "technicalPermissionId", ct);
            AddFact(facts, "Acceso", Name(access));
            AddFact(facts, "Aplicación", Name(await PublicResourceAsync<BusinessApplication>(proposed, "businessApplicationId", ct)));
            primary ??= Link(person);
        }
        else if (item.EntityType is nameof(Person) or nameof(Account))
        {
            if (item.EntityType == nameof(Account)) AddFact(facts, "Identidad", Name(person));
            AddPositiveCount(facts, "Cuentas", ModelChangeReviewProjection.Property(proposed, "accountIds"));
            AddPositiveCount(facts, "Destinos", ModelChangeReviewProjection.Property(proposed, "destinations"));
            if (item.EntityType == nameof(Person)) AddFact(facts, "Alcance", Text(proposed, "applicationScope"));
        }
        else if (item.EntityType == nameof(ScheduledJob))
            AddFact(facts, "Tipo", Text(proposed, "jobType") switch { "Report" => "Reporte", "ConnectorRead" => "Lectura de Conector", _ => "Proceso programado" });
        return new(operation, resource, facts, primary);
    }
}

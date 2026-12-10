using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed class ResponsibleManagementService : IResponsibleManagementService
{
    private readonly IApplicationDataSession _data;
    public ResponsibleManagementService(
        IApplicationDataSession data
    )
    {
        _data = data;
    }

    public async Task<IReadOnlyList<ResponsibleRow>> GetAllAsync(
        CancellationToken cancellationToken = default
    )
    {
        var persons = await _data.Query<Person>().ToListAsync(cancellationToken);
        var personById = persons.ToDictionary(x => x.Id);
        var technicalPlatforms = await _data.Query<TechnicalPlatform>().OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var applications = await _data.Query<BusinessApplication>().OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var technicalPlatformById = technicalPlatforms.ToDictionary(x => x.Id);
        var applicationIds = applications.Select(x => x.Id).ToArray();
        var applicationPlatformRows = await ApplicationPlatformScopeQuery.From(_data.Query<BusinessApplicationConnector>())
            .Where(x => applicationIds.Contains(x.BusinessApplicationId))
            .OrderBy(x => x.TechnicalPlatformId)
            .ToListAsync(cancellationToken);
        var applicationPlatformNames = applicationPlatformRows
            .GroupBy(x => x.BusinessApplicationId)
            .ToDictionary(
                x => x.Key,
                x => string.Join(", ", x.Select(item => technicalPlatformById.GetValueOrDefault(item.TechnicalPlatformId)?.Name).Where(name => !string.IsNullOrWhiteSpace(name))));
        var rows = new List<ResponsibleRow>();
        foreach (var technicalPlatform in technicalPlatforms)
        {
            rows.Add(BuildTechnicalPlatform(technicalPlatform, "functionalOwnerPersonId", "Responsable funcional", technicalPlatform.FunctionalOwnerPersonId, personById));
            rows.Add(BuildTechnicalPlatform(technicalPlatform, "technicalOwnerPersonId", "Responsable técnico", technicalPlatform.TechnicalOwnerPersonId, personById));
            rows.Add(BuildTechnicalPlatform(technicalPlatform, "securityOwnerPersonId", "Responsable de seguridad", technicalPlatform.SecurityOwnerPersonId, personById));
        }
        foreach (var app in applications)
        {
            var platformNames = applicationPlatformNames.GetValueOrDefault(app.Id) ?? string.Empty;
            rows.Add(BuildApplication(app, platformNames, "functionalOwnerPersonId", "Responsable funcional", app.FunctionalOwnerPersonId, personById));
            rows.Add(BuildApplication(app, platformNames, "technicalOwnerPersonId", "Responsable técnico", app.TechnicalOwnerPersonId, personById));
        }
        var positions = await _data.Query<Position>().Where(position => position.Status != "Pending")
            .OrderBy(position => position.Name).ToListAsync(cancellationToken);
        foreach (var position in positions)
        {
            personById.TryGetValue(position.ResponsiblePersonId ?? 0, out var person);
            rows.Add(new ResponsibleRow($"position-{position.PublicId}-responsiblePersonId", "Posición laboral",
                position.PublicId, position.Name, position.Code, string.Empty, "responsiblePersonId", "Responsable de la Posición",
                person?.PublicId, PersonName(person), person?.Email ?? string.Empty, position.Criticality, position.Status,
                person is not null, position.RowVersion.ToArray()));
        }
        return rows;
    }

    private static ResponsibleRow BuildTechnicalPlatform(
        TechnicalPlatform s,
        string field,
        string responsibility,
        long? ownerId,
        IReadOnlyDictionary<long, Person> persons
    )
    {
        persons.TryGetValue(ownerId ?? 0, out var person);
        return new ResponsibleRow($"technicalPlatform-{s.PublicId}-{field}", "Plataforma Técnica", s.PublicId, s.Name, s.Code, s.Name, field, responsibility, person?.PublicId, PersonName(person), person?.Email ?? string.Empty, s.Criticality, s.Status, person is not null, s.RowVersion.ToArray());
    }

    private static ResponsibleRow BuildApplication(
        BusinessApplication app,
        string technicalPlatformNames,
        string field,
        string responsibility,
        long? ownerId,
        IReadOnlyDictionary<long, Person> persons
    )
    {
        persons.TryGetValue(ownerId ?? 0, out var person);
        return new ResponsibleRow($"application-{app.PublicId}-{field}", "Aplicación", app.PublicId, app.Name, app.Code, string.IsNullOrWhiteSpace(technicalPlatformNames) ? "Sin plataforma técnica vinculada" : technicalPlatformNames, field, responsibility, person?.PublicId, PersonName(person), person?.Email ?? string.Empty, app.Criticality, app.Status, person is not null, app.RowVersion.ToArray());
    }

    private static string PersonName(
        Person? p
    )
    {
        return p is null ? "Sin asignar" : string.Join(' ', new[] { p.FirstName, p.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim() is { Length: > 0 } name ? name : p.Email;
    }
}

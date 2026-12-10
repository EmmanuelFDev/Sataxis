using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

internal static class ReportRootKeyParity
{
    internal static async Task AssertAsync(EffectiveAccessCalculationService calculator, IEnumerable<long> personIds,
        DateTimeOffset effectiveAt)
    {
        var ids = personIds.ToArray();
        var expected = new HashSet<EffectiveAccessCalculationService.ReportRootKey>();
        foreach (var personId in ids.Distinct())
        {
            var accesses = await calculator.CalculateRootsForReportAsync(personId, effectiveAt, CancellationToken.None);
            if (accesses is null) continue;
            foreach (var access in accesses)
            foreach (var origin in access.ExpectedOrigins.Where(x => !x.ParentTechnicalRoleId.HasValue))
            {
                if (origin.SourceType == "TechnicalAssignmentSource")
                    expected.Add(new(personId, access.IsRole, access.AccessId, origin.AccountId, false));
                else if (ApplicationConnectorAccountRecipientAccessService.IsPolicyOrigin(origin))
                    expected.Add(new(personId, access.IsRole, access.AccessId, origin.AccountId, true));
            }
        }
        var actual = await calculator.CalculateRootKeysForReportAsync(ids, effectiveAt, CancellationToken.None);
        Assert.True(expected.SetEquals(actual), $"Raíces diferentes. Esperadas: {string.Join("; ", expected)}. Obtenidas: {string.Join("; ", actual)}.");
    }
}

public sealed class ReportRootBatchSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SharedRootsReadByWindowKeepInactiveAndMissingPeopleOutWithoutQueriesPerPerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var people = Enumerable.Range(0, 260).Select(i => new Person
        {
            EmployeeNumber = $"BATCH-{i:D4}", FirstName = $"Persona {i:D4}", EmploymentStatus = "Active"
        }).ToArray();
        var excluded = new[]
        {
            new Person { EmployeeNumber = "BATCH-INACTIVE", FirstName = "Inactiva", EmploymentStatus = "Inactive" },
            new Person { EmployeeNumber = "BATCH-PENDING", FirstName = "Alta pendiente", EmploymentStatus = "Active", CreationPending = true },
            new Person { EmployeeNumber = "BATCH-DELETED", FirstName = "Eliminada", EmploymentStatus = "Active", IsDeleted = true }
        };
        var laborRole = new LaborRole { Code = "BATCH-LABOR", Name = "Rol laboral compartido" };
        var role = new TechnicalRole { Code = "BATCH-TECH", Name = "Rol técnico compartido", Status = "Active" };
        setup.AddRange(people); setup.AddRange(excluded); setup.AddRange(laborRole, role);
        await setup.SaveChangesAsync();
        setup.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id });
        setup.AddRange(people.Concat(excluded.Where(person => !person.CreationPending && !person.IsDeleted))
            .Select(person => new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id, LaborRoleId = laborRole.Id, Status = "Active", AssignmentReason = "Prueba de lectura por conjunto"
        }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        IReadOnlySet<EffectiveAccessCalculationService.ReportRootKey> roots;
        using (ReportReadBudget.Begin())
            roots = await new EffectiveAccessCalculationService(db).CalculateRootKeysForReportAsync(
                people.Concat(excluded).Select(person => person.Id).Concat([people[0].Id, long.MaxValue]),
                DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(260, roots.Count);
        Assert.All(roots, root => { Assert.True(root.IsRole); Assert.True(root.ExpandRole); Assert.Equal(role.Id, root.AccessId); Assert.Null(root.AccountId); });
        Assert.Equal(people.Select(x => x.Id).Order(), roots.Select(x => x.PersonId).Order());
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["ServerRoundtrips"]) < 90,
            "Las consultas dependen de tres ventanas, no de las 260 Personas.");
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 2_000_000,
            "La lectura de raíces transporta claves y datos de vigencia, sin cuerpos completos del catálogo.");
        await ReportRootKeyParity.AssertAsync(new EffectiveAccessCalculationService(db),
            new[] { people[0].Id, people[129].Id, people[259].Id }.Concat(excluded.Select(x => x.Id)), DateTimeOffset.UtcNow);
    }
}

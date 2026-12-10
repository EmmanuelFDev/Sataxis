using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationWorkbenchPresentationTests
{
    [Fact]
    public async Task PreviewPrimaryPositionUsesOnlyTheCurrentPrimaryAssignmentWithinScope()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"preview-primary-position-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var instant = DateTimeOffset.UtcNow;
        var people = Enumerable.Range(1, 5).Select(index => new Person
        {
            EmployeeNumber = $"PREVIEW-{index}", FirstName = $"Persona {index}"
        }).ToArray();
        var type = new OrganizationUnitType { Code = "PREVIEW", Name = "Tipo" };
        var position = new Position { Code = "CASHIER", Name = "Cajero" };
        db.AddRange(people);
        db.AddRange(type, position);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "PREVIEW", Name = "Unidad", OrganizationUnitTypeId = type.Id };
        db.Add(unit);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        db.AddRange(
            new PersonOrganizationalAssignment { PersonId = people[0].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = instant },
            new PersonOrganizationalAssignment { PersonId = people[1].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = false, ValidFrom = instant.AddDays(-1) },
            new PersonOrganizationalAssignment { PersonId = people[1].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = instant.AddDays(1) },
            new PersonOrganizationalAssignment { PersonId = people[2].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = instant.AddDays(-1), ValidTo = instant },
            new PersonOrganizationalAssignment { PersonId = people[3].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = instant.AddDays(-1), IsDeleted = true },
            new PersonOrganizationalAssignment { PersonId = people[4].Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = instant.AddDays(-1) });
        await db.SaveChangesAsync();

        var loaderType = typeof(ReportService).Assembly.GetType("SATAxis.Infrastructure.Operations.CertificationWorkbenchScopeEntityLoader", true)!;
        var loader = Activator.CreateInstance(loaderType, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, args: new object[] { new EfApplicationDataSession(db) }, culture: null)!;
        var query = (Task<IReadOnlyDictionary<Guid, string>>)loaderType
            .GetMethod("LoadPrimaryPositionNamesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(loader, new object[] { people.Take(4).Select(person => person.Id).ToArray(), instant, CancellationToken.None })!;
        var names = await query;
        Assert.Single(names);
        Assert.Equal("Cajero", names[people[0].PublicId]);
    }

    [Fact]
    public void PreviewRetainsEveryResolvedIdentityAndAccessBeyondTheFormerSampleLimits()
    {
        // Prueba de proyección pura: no acredita consultas ni restricciones de base de datos.
        var assembly = typeof(ReportService).Assembly;
        var sourceType = assembly.GetType("SATAxis.Infrastructure.Operations.CertificationWorkbenchScopeProjectionSource", true)!;
        var source = Activator.CreateInstance(sourceType, nonPublic: true)!;
        void Set(string key, object value) => sourceType.GetProperty(key, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(source, value);
        Set("ScopeType", "All"); Set("IsPersonScope", false); Set("IncludeOrganizationDescendants", false); Set("SelectedPersonCount", 135);
        foreach (var key in new[] { "TribeCode", "SquadCode", "ChapterCode", "GuildCode" }) Set(key, "");
        var people = Enumerable.Range(1, 135).Select(i => new Person { Id = i, FirstName = $"Persona {i}", EmployeeNumber = i.ToString() }).ToArray();
        Set("PersonIds", people.Select(x => x.Id).ToArray()); Set("Persons", people);
        Set("Accounts", Enumerable.Range(1, 135).Select(i => new Account { Id = i, Username = $"Cuenta {i}", PersonId = i }).ToArray());
        Set("Connectors", Array.Empty<Connector>()); Set("BusinessApplications", Array.Empty<BusinessApplication>());
        Set("Roles", Enumerable.Range(1, 95).Select(i => new TechnicalRole { Id = i, Code = $"ROL-{i}", Name = $"Rol {i}" }).ToArray());
        Set("Permissions", Enumerable.Range(1, 95).Select(i => new TechnicalPermission { Id = i, Code = $"PERM-{i}", Name = $"Permiso {i}" }).ToArray());
        var scope = assembly.GetType("SATAxis.Infrastructure.Operations.CertificationWorkbenchScopeProjector", true)!
            .GetMethod("Project", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { source });
        var preview = assembly.GetType("SATAxis.Infrastructure.Operations.CertificationWorkbenchPreviewProjector", true)!
            .GetMethod("Project", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[]
            {
                scope, "All", "Organizational",
                new Dictionary<Guid, string> { [people[0].PublicId] = "Cajero" }
            });
        var json = JsonSerializer.SerializeToElement(preview);
        Assert.Equal(135, json.GetProperty("persons").GetArrayLength());
        Assert.Equal(135, json.GetProperty("accounts").GetArrayLength());
        Assert.Equal(190, json.GetProperty("expectedRows").GetArrayLength());
        Assert.Equal(190, json.GetProperty("expectedRowsTotal").GetInt32());
        Assert.Equal(95, json.GetProperty("roles").GetArrayLength());
        Assert.Equal(95, json.GetProperty("permissions").GetArrayLength());
        Assert.All(json.GetProperty("expectedRows").EnumerateArray(), row => Assert.NotEqual(Guid.Empty, row.GetProperty("id").GetGuid()));
        Assert.Contains(json.GetProperty("persons").EnumerateArray(), row => row.GetProperty("displayName").GetString()!.Trim() == "Persona 135");
        var firstPerson = json.GetProperty("persons").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == people[0].PublicId);
        Assert.Equal("Cajero", firstPerson.GetProperty("primaryPositionName").GetString());
        var unassignedPerson = json.GetProperty("persons").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == people[1].PublicId);
        Assert.Equal(JsonValueKind.Null, unassignedPerson.GetProperty("primaryPositionName").ValueKind);
    }
}

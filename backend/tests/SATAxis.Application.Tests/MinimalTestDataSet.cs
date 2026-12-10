using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

/// <summary>Set ejecutable mínimo, exclusivo de las regresiones; no se registra en el producto.</summary>
internal sealed class MinimalTestDataSet(SataxisDbContext db, TestDataSetDefinition definition) : ITestDataSet
{
    public TestDataSetDefinition Definition { get; } = definition;
    public bool FailAfterInsert { get; set; }
    public int LoadCalls { get; private set; }
    private string EmployeeNumber => "SET-FIXTURE-" + Definition.Identifier;
    private string CompletedParameter => "FixtureSet." + Definition.Identifier;

    public async Task<DemoDataStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var person = await db.Persons.AsNoTracking().SingleOrDefaultAsync(person => person.EmployeeNumber == EmployeeNumber, cancellationToken);
        var completed = await db.SystemParameters.AsNoTracking().Where(parameter => parameter.Key == CompletedParameter)
            .Select(parameter => parameter.Value).FirstOrDefaultAsync(cancellationToken);
        return Status(person is not null && completed == "true", person?.EmploymentStatus == "Active", person is not null);
    }

    public async Task<DemoDataStatusDto> LoadAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default)
    {
        LoadCalls++;
        var person = await db.Persons.SingleOrDefaultAsync(person => person.EmployeeNumber == EmployeeNumber, cancellationToken);
        if (person is null)
        {
            db.Persons.Add(new Person { EmployeeNumber = EmployeeNumber, FirstName = "Prueba", LastName = "Set",
                EmploymentStatus = "Active", PublicId = TestDataPublicIds.ForSet<Person>(Definition.Identifier, "persona") });
            await db.SaveChangesAsync(cancellationToken);
        }
        if (FailAfterInsert) throw new InvalidOperationException("Fallo controlado después de guardar la Persona del set.");
        var complete = await db.SystemParameters.SingleOrDefaultAsync(parameter => parameter.Key == CompletedParameter, cancellationToken);
        if (complete is null) { complete = new SystemParameter { Key = CompletedParameter, Group = "TestData" }; db.SystemParameters.Add(complete); }
        complete.Value = "true";
        await db.SaveChangesAsync(cancellationToken);
        await progress.ReportAsync(new TestDataProgressUpdate(80, 1, 1, "Set mínimo de prueba cargado"), cancellationToken);
        return await GetStatusAsync(cancellationToken);
    }

    public async Task<DemoDataStatusDto> ActivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default)
        => (await GetStatusAsync(cancellationToken)).HasManagedRecords
            ? await SetActiveAsync("Active", cancellationToken)
            : await LoadAsync(comment, progress, cancellationToken);
    public Task<DemoDataStatusDto> DeactivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default)
        => SetActiveAsync("Inactive", cancellationToken);

    private async Task<DemoDataStatusDto> SetActiveAsync(string status, CancellationToken cancellationToken)
    {
        var person = await db.Persons.SingleOrDefaultAsync(person => person.EmployeeNumber == EmployeeNumber, cancellationToken);
        if (person is not null) { person.EmploymentStatus = status; await db.SaveChangesAsync(cancellationToken); }
        return await GetStatusAsync(cancellationToken);
    }

    public async Task<DemoDataStatusDto> RemoveAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default)
    {
        var people = await db.Persons.IgnoreQueryFilters().Where(person => person.EmployeeNumber == EmployeeNumber)
            .Select(person => person.Id).ToArrayAsync(cancellationToken);
        var parameters = await db.SystemParameters.IgnoreQueryFilters().Where(parameter => parameter.Key == CompletedParameter)
            .Select(parameter => parameter.Id).ToArrayAsync(cancellationToken);
        await db.HardDeleteAsync<Person>(people, cancellationToken);
        await db.HardDeleteAsync<SystemParameter>(parameters, cancellationToken);
        return await GetStatusAsync(cancellationToken);
    }

    private DemoDataStatusDto Status(bool loaded, bool active, bool records)
        => new(loaded, loaded && active, loaded ? active ? "Active" : "Inactive" : "NotLoaded", Definition.ScenarioRevision,
            loaded ? DateTimeOffset.UtcNow : null, 0, records ? 1 : 0, 0, 0, 0, 0, 0, 0, 0, records ? 1 : 0)
        { HasManagedRecords = records, SetIdentifier = Definition.Identifier, SetName = Definition.Name };
}

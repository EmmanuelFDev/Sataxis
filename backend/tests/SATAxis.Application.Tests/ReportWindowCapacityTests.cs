using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportWindowCapacityTests
{
    [Fact]
    public void ExplicitWindowCapacityKeepsDefaultLimitRowLimitAndNestedScope()
    {
        const long mib = 1024 * 1024;
        using var original = ReportReadBudget.Begin();
        using (var wider = ReportReadBudget.BeginForWindow(64 * mib))
        {
            Assert.Same(wider, ReportReadBudget.Current);
            wider.Charge(20 * mib);
            Assert.False(wider.WindowExceeded);
            Assert.False(wider.HasSpareCapacity);
            Assert.Throws<InvalidOperationException>(() => wider.Charge(45 * mib));
            Assert.True(wider.WindowExceeded);
        }
        Assert.Same(original, ReportReadBudget.Current);
        Assert.Equal(4 * mib, ReportReadBudget.RowBytes);
        Assert.Throws<InvalidOperationException>(() => original.Charge(16 * mib + 1));
        Assert.True(original.WindowExceeded);
        Assert.Throws<ArgumentOutOfRangeException>(() => ReportReadBudget.BeginForWindow(15 * mib));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReportReadBudget.BeginForWindow(65 * mib));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task GeneratedOutputShrinksBeforeDeliveryAndKeepsEveryRootInOrder()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var people = Enumerable.Range(0, 100).Select(i => new Person
            { EmployeeNumber = $"WINDOW-{i:D3}", FirstName = $"Persona {i:D3}" }).ToArray();
        db.AddRange(people); await db.SaveChangesAsync();
        var text = new string('x', 100_000);
        Func<long[], Task<List<Dictionary<string, string>>>> read = ids => Task.FromResult(ids.Select(id =>
            new Dictionary<string, string> { ["id"] = id.ToString(), ["texto"] = text }).ToList());
        // Este iterador sólo usa su IQueryable y el lector recibido; no necesita
        // dependencias de presentación ni un generador de documentos simulado.
        var service = (ReportService)RuntimeHelpers.GetUninitializedObject(typeof(ReportService));
        var method = typeof(ReportService).GetMethod("CanonicalKeyWindowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var windows = (IAsyncEnumerable<List<Dictionary<string, string>>>)method.Invoke(service,
            [db.Persons.AsNoTracking().Where(person => person.EmployeeNumber.StartsWith("WINDOW-")).Select(person => person.Id),
                read, CancellationToken.None, 16L * 1024 * 1024])!;
        var ids = new List<long>();
        await foreach (var window in windows)
        {
            Assert.True(window.Sum(row => row.Values.Sum(value => (long)value.Length)) <= 8_388_608);
            ids.AddRange(window.Select(row => long.Parse(row["id"])));
        }
        Assert.Equal(people.Select(person => person.Id).Order(), ids);
        Assert.Equal(100, ids.Count);
        Assert.Equal(100, ids.Distinct().Count());
    }
}

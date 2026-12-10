using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PersistenceConcurrencyDiagnosticSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ABlockedDiagnosticReadKeepsTheOriginalFailureAndHasABoundedBudget()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var entity = new TechnicalPlatform { Code = "BLOQUEO", Name = "Inicial" };
        db.Add(entity); await db.SaveChangesAsync();
        await using var blocker = fixture.CreateContext();
        var current = await blocker.TechnicalPlatforms.SingleAsync(); current.Name = "Confirmado";
        await blocker.SaveChangesAsync();
        entity.Name = "Borrador";
        var original = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
        original.Data.Clear();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.TechnicalPlatform SET Name = Name WHERE Id = {entity.Id}");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await DbUpdateConcurrencyDiagnosticCapture.CaptureAndAttachAsync(original, default);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(8), elapsed.Elapsed.ToString());
        Assert.True(PersistenceConcurrencyDiagnostic.TryRead(original, out var diagnostic));
        var entry = Assert.Single(diagnostic.Entries);
        Assert.Equal(entity.Id.ToString(), entry.PrimaryKey["Id"]);
        Assert.NotEmpty(entry.OriginalConcurrencyValues);
        Assert.StartsWith("No disponible", entry.DatabaseState);
        await transaction.RollbackAsync();
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SaveOutsideAnExplicitTransactionCapturesSafeVersionsAndTheExecutionPhase()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var entity = new TechnicalPlatform { Code = "DIAG", Name = "Inicial", Description = "Contenido privado que no debe copiarse" };
        db.Add(entity); await db.SaveChangesAsync();
        await using (var other = fixture.CreateContext())
        { var current = await other.TechnicalPlatforms.SingleAsync(); current.Name = "Cambio confirmado"; await other.SaveChangesAsync(); }
        entity.Name = "Borrador conservado";
        using var phase = new PersistenceConcurrencyPhase("Preparación de prueba", false);
        var exception = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
        Assert.True(PersistenceConcurrencyDiagnostic.TryRead(exception, out var diagnostic));
        var entry = Assert.Single(diagnostic.Entries);
        Assert.Equal(nameof(TechnicalPlatform), entry.EntityType);
        Assert.Equal("sataxis.TechnicalPlatform", entry.TableName);
        Assert.Equal(entity.Id.ToString(), entry.PrimaryKey["Id"]);
        Assert.NotEqual(entry.OriginalConcurrencyValues["RowVersion"], entry.DatabaseConcurrencyValues["RowVersion"]);
        var failure = new ExecutionFailureClassifier().Classify(new InvalidOperationException("Contexto de ejecución", exception));
        Assert.False(failure.Retryable);
        Assert.Contains("Preparación de prueba", failure.TechnicalDetails);
        Assert.DoesNotContain(entity.Description, failure.TechnicalDetails);
        Assert.DoesNotContain(entity.Name, failure.TechnicalDetails);
        using var result = JsonDocument.Parse(failure.ResultJson);
        Assert.Equal("Preparación de prueba", result.RootElement.GetProperty("phase").GetString());
        Assert.False(result.RootElement.GetProperty("externalMutationStarted").GetBoolean());
    }
}

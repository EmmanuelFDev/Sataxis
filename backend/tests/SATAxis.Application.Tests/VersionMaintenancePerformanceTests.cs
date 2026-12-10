using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class VersionMaintenancePerformanceTests
{
    [Fact]
    public async Task SavingMetadataDoesNotRescanTheGraphForEveryEditableRelationship()
    {
        // Se cuenta trabajo de seguimiento de EF, no concurrencia ni semántica SQL.
        var detectionCount = 0;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("version-maintenance-" + Guid.NewGuid().ToString("N"))
            .LogTo(_ => detectionCount++, [CoreEventId.DetectChangesStarting])
            .Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        try
        {
            var parameter = new SystemParameter { Key = "PruebaRendimiento", Value = "Inicial", ValueType = "String", Group = "Pruebas" };
            db.SystemParameters.Add(parameter);
            await db.SaveChangesAsync();
            parameter.Value = "Actualizado";
            detectionCount = 0;

            await db.SaveChangesAsync();

            Assert.InRange(detectionCount, 1, 4);
            Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
            db.ChangeTracker.Clear();
            Assert.Equal("Actualizado", (await db.SystemParameters.SingleAsync()).Value);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavingUnrelatedMetadataPreservesCallersChangeDetectionSetting(bool automaticDetection)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("deviation-tracking-setting-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        try
        {
            var parameter = new SystemParameter { Key = "PruebaSeguimiento", Value = "Inicial", ValueType = "String", Group = "Pruebas" };
            db.SystemParameters.Add(parameter);
            await db.SaveChangesAsync();
            db.ChangeTracker.AutoDetectChangesEnabled = automaticDetection;
            parameter.Value = "Actualizado";
            db.Entry(parameter).Property(x => x.Value).IsModified = true;

            await db.SaveChangesAsync();

            Assert.Equal(automaticDetection, db.ChangeTracker.AutoDetectChangesEnabled);
            db.ChangeTracker.Clear();
            Assert.Equal("Actualizado", (await db.SystemParameters.SingleAsync()).Value);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SourceRevisionFailureRestoresTheCallersChangeDetectionSetting(bool automaticDetection)
    {
        // Sólo se prueba seguimiento y recuperación del contexto; no integridad relacional.
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("source-revision-tracking-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        try
        {
            var connection = new TechnicalConnection { Code = "ORIGEN", Name = "Origen de prueba", ConfigurationJson = "{}" };
            db.TechnicalConnections.Add(connection);
            await db.SaveChangesAsync();
            db.ChangeTracker.AutoDetectChangesEnabled = automaticDetection;
            connection.ConfigurationJson = "configuración inválida";
            db.ChangeTracker.DetectChanges();

            await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => db.SaveChangesAsync());

            Assert.Equal(automaticDetection, db.ChangeTracker.AutoDetectChangesEnabled);
            connection.ConfigurationJson = "{}";
            connection.Name = "Origen corregido";
            db.ChangeTracker.DetectChanges();
            await db.SaveChangesAsync();
            Assert.Equal(automaticDetection, db.ChangeTracker.AutoDetectChangesEnabled);
            db.ChangeTracker.Clear();
            Assert.Equal("Origen corregido", (await db.TechnicalConnections.SingleAsync()).Name);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task SavingAnUnmarkedChangePreservesTheCallersDetectionOptOut()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("deteccion-explicita-" + Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        try
        {
            var parameter = new SystemParameter { Key = "PruebaDeteccionExplicita", Value = "Inicial", ValueType = "String", Group = "Pruebas" };
            db.Add(parameter);
            await db.SaveChangesAsync();
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var scans = 0;
            db.ChangeTracker.DetectingAllChanges += (_, _) => scans++;
            parameter.Value = "Sin marcar";

            Assert.Equal(0, await db.SaveChangesAsync());

            Assert.Equal(0, scans);
            Assert.False(db.ChangeTracker.AutoDetectChangesEnabled);
            Assert.Equal("Inicial", (await db.SystemParameters.AsNoTracking().SingleAsync()).Value);
            db.Entry(parameter).Property(x => x.Value).IsModified = true;
            Assert.Equal(1, await db.SaveChangesAsync());
            Assert.False(db.ChangeTracker.AutoDetectChangesEnabled);
            Assert.Equal("Sin marcar", (await db.SystemParameters.AsNoTracking().SingleAsync()).Value);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}

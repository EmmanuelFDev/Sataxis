using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Positions;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PositionStatusContractTests
{
    [Theory]
    [InlineData("Draft")]
    [InlineData("Archived")]
    public async Task SaveRejectsUnsupportedPositionStatus(string status)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"position-status-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var service = new PositionLaborRoleModelService(db, null!, null!, null!, null!);
        var request = new SavePositionLaborRoleModelRequest(
            "POS-STATUS",
            "Posición de estado",
            null,
            "Medium",
            status,
            [],
            null,
            null);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SaveAsync(null, request));

        Assert.Equal("El estado de la Posición Laboral debe ser Activa o Inactiva.", exception.Message);
        Assert.Empty(db.Positions);
    }
}

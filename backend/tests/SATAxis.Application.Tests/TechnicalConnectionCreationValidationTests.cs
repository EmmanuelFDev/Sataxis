using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class TechnicalConnectionCreationValidationTests
{
    [Theory]
    [InlineData(null, "Conexión")]
    [InlineData("", "Conexión")]
    [InlineData("   ", "Conexión")]
    [InlineData("CONN", null)]
    [InlineData("CONN", "")]
    [InlineData("CONN", "   ")]
    public async Task CreateAsync_RejectsMissingCodeOrNameBeforePersistence(string? code, string? name)
    {
        // Esta validación debe terminar antes de consultar la base o manipular secretos.
        var service = new TechnicalConnectionConsoleApplicationService(null!, null!, null!);
        var payload = JsonSerializer.SerializeToElement(new { code, name, technicalPlatformId = Guid.NewGuid() });

        var response = await service.CreateAsync(payload);

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Contains("obligatorios", JsonSerializer.Serialize(response.Value));
    }
}

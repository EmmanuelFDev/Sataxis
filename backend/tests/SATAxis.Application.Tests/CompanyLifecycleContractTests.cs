using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class CompanyLifecycleContractTests
{
    [Fact]
    public async Task PublicCompanyCreationIsDisabledBeforeCallingTheGovernedService()
    {
        var inheritedCreate = typeof(CompaniesController).GetMethod(nameof(CompaniesController.Create),
            [typeof(Company), typeof(CancellationToken)])!;
        Assert.Contains(inheritedCreate.CustomAttributes, attribute => attribute.AttributeType == typeof(NonActionAttribute));
        var controller = new CompaniesController(null!, null!, null!);
        var response = await controller.CreateCompany(new CreateCompanyRequest
        {
            Code = "FUTURA", Name = "Empresa futura", LegalName = "Empresa futura", TaxId = null, Description = ""
        }, CancellationToken.None);
        var result = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status501NotImplemented, result.StatusCode);
        Assert.Contains("COMPANY_CREATION_NOT_IMPLEMENTED", result.Value?.ToString());
    }

    [Fact]
    public async Task AdministrativeDeletionIsNotAnApiAction()
    {
        var controller = new CompaniesController(null!, null!, null!);
        var deleteMethod = typeof(CompaniesController).GetMethod(
            nameof(CompaniesController.Delete),
            [typeof(Guid), typeof(CancellationToken)]);
        var deleteViaPostMethod = typeof(CompaniesController).GetMethod(
            nameof(CompaniesController.DeleteViaPost),
            [typeof(Guid), typeof(CancellationToken)]);

        Assert.NotNull(deleteMethod);
        Assert.NotNull(deleteViaPostMethod);
        Assert.Contains(deleteMethod!.CustomAttributes, attribute => attribute.AttributeType == typeof(NonActionAttribute));
        Assert.Contains(deleteViaPostMethod!.CustomAttributes, attribute => attribute.AttributeType == typeof(NonActionAttribute));

        var deleteResult = Assert.IsType<ObjectResult>(
            await controller.Delete(Guid.NewGuid(), CancellationToken.None));
        var deleteViaPostResult = Assert.IsType<ObjectResult>(
            await controller.DeleteViaPost(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(StatusCodes.Status405MethodNotAllowed, deleteResult.StatusCode);
        Assert.Equal(StatusCodes.Status405MethodNotAllowed, deleteViaPostResult.StatusCode);
        Assert.Contains("no está disponible", deleteResult.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no está disponible", deleteViaPostResult.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}

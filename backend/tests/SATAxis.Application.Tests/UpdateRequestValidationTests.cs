using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using SATAxis.Api.Validation;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class UpdateRequestValidationTests
{
    [Theory]
    [InlineData(typeof(PutCompanyRequest), true)]
    [InlineData(typeof(PatchRequest<PutCompanyRequest>), true)]
    [InlineData(typeof(Company), false)]
    public void OnlyExplicitUpdateContractsUseThisValidation(Type type, bool expected)
        => Assert.Equal(expected, UpdateRequestValidation.IsTypedUpdate(type));

    [Fact]
    public void ErrorsKeepFieldLocationsButDoNotExposeEnglishFrameworkMessagesOrReceivedValues()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/api/companies";
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("$.name", "The JSON value 'dato-privado-de-prueba' could not be converted to System.String.");
        var context = new ActionContext(http, new RouteData(), new ActionDescriptor(), modelState);

        var result = UpdateRequestValidation.CreateProblem(context);

        Assert.Equal(400, result.Status);
        Assert.Equal("La solicitud contiene datos inválidos.", result.Title);
        Assert.Equal("/api/companies", result.Instance);
        Assert.Equal("El campo falta o contiene un valor no admitido por el contrato de actualización.", Assert.Single(result.Errors["$.name"]));
    }
}

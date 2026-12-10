using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.Common;

namespace SATAxis.Application.Tests;

public sealed class ConcurrencyErrorContractTests
{
    [Theory]
    [InlineData("/api/applications/definition")]
    [InlineData("/api/enterpriselookups/technicalaccessresources")]
    public void DeniedOperationsUseTheAuthorizationContract(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        var error = SataxisErrorCatalog.Resolve(context, new UnauthorizedAccessException("Detalle interno"), HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("AUTHORIZATION_DENIED", error.Code);
        Assert.Equal("No tenés permiso para realizar esta acción.", error.UserMessage);
    }

    [Fact]
    public void RejectedLoginKeepsItsCredentialMessage()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/auth/login/";
        var error = SataxisErrorCatalog.Resolve(context, new UnauthorizedAccessException(), HttpStatusCode.Forbidden);
        Assert.Equal("Usuario o clave incorrectos, o usuario bloqueado.", error.UserMessage);
    }

    [Fact]
    public void ModelStateConflictsUse409AndPreserveTheirBusinessMessage()
    {
        const string message = "Existe un cambio pendiente que afecta a este recurso.";
        var error = SataxisErrorCatalog.Resolve(new DefaultHttpContext(), new ResourceVersionConflictException(message), HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal(message, error.UserMessage);
        Assert.Equal("E", error.Severity);
    }

    [Theory]
    [InlineData("companies")]
    [InlineData("costcenters")]
    [InlineData("organizationunittypes")]
    [InlineData("businessprocesses")]
    [InlineData("technicalplatforms")]
    [InlineData("applications")]
    public void PersistedVersionConflictsUse409WithoutExposingDatabaseDetails(string resource)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = $"/api/{resource}/{Guid.NewGuid()}";
        var error = SataxisErrorCatalog.Resolve(context,
            new DbUpdateConcurrencyException("Detalle SQL interno de prueba"), HttpStatusCode.InternalServerError);
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal("E", error.Severity);
        Assert.Contains("Recargue", error.UserMessage);
        Assert.DoesNotContain("SQL", error.UserMessage);
        Assert.DoesNotContain("Detalle", error.UserMessage);
    }

    [Fact]
    public void AProviderConcurrencySubtypeKeepsTheConflictContract()
    {
        var error = SataxisErrorCatalog.Resolve(new DefaultHttpContext(), new DerivedConcurrencyException(), HttpStatusCode.InternalServerError);
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.DoesNotContain("Detalle", error.UserMessage);
    }

    private sealed class DerivedConcurrencyException() : DbUpdateConcurrencyException("Detalle interno del proveedor");

    [Fact]
    public void AnUnrelatedDatabaseFailureIsNotPresentedAsAStaleVersion()
    {
        var error = SataxisErrorCatalog.Resolve(new DefaultHttpContext(), new DbUpdateException("Fallo de persistencia simulado"), HttpStatusCode.InternalServerError);
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
    }

    [Fact]
    public void AValidationFailureRetainsItsOwnStatus()
    {
        var error = SataxisErrorCatalog.Resolve(new DefaultHttpContext(), new InvalidOperationException("La referencia no es válida."), HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("La referencia no es válida.", error.UserMessage);
    }

    [Theory]
    [InlineData("validation")]
    [InlineData("argument")]
    [InlineData("argument-null")]
    public void ExplicitInputFailuresRemain400InsteadOfBecoming500(string kind)
    {
        Exception exception = kind switch
        {
            "validation" => new System.ComponentModel.DataAnnotations.ValidationException("El Rol seleccionado no está disponible."),
            "argument-null" => new ArgumentNullException("sysRoleIds"),
            _ => new ArgumentException("Invalid technical input", "sysRoleIds")
        };
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/sysusers";
        var error = SataxisErrorCatalog.Resolve(context, exception, HttpStatusCode.InternalServerError);
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("E", error.Severity);
        Assert.DoesNotContain("Invalid technical", error.UserMessage);
        Assert.DoesNotContain("Value cannot", error.UserMessage);
        if (kind == "validation") Assert.Equal(exception.Message, error.UserMessage);
    }
}

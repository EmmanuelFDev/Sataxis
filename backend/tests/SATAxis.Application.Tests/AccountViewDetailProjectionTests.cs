using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class AccountViewDetailProjectionTests
{
    [Fact]
    public void ReadDetailRouteRequiresAccountReadPermission()
    {
        var authorization = typeof(AccountViewDetailController)
            .GetCustomAttribute<ResourcePermissionAttribute>();
        var controllerRoute = typeof(AccountViewDetailController)
            .GetCustomAttribute<RouteAttribute>();
        var actionRoute = typeof(AccountViewDetailController)
            .GetMethod(nameof(AccountViewDetailController.Get))!
            .GetCustomAttribute<HttpGetAttribute>();

        Assert.Equal([AccountPermissions.Read], Assert.IsType<ResourcePermissionRequirement>(Assert.Single(authorization!.GetRequirements())).AnyOf);
        Assert.Equal("api/accounts", controllerRoute?.Template);
        Assert.Equal("{id}/viewdetail", actionRoute?.Template);
    }

    [Fact]
    public void ProjectionMatchesEditorSelectionWithoutExposingOtherAccounts()
    {
        var personId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        var platformId = Guid.NewGuid();
        var connectorId = Guid.NewGuid();
        var retiringConnectorId = Guid.NewGuid();
        var assignedApp = Guid.NewGuid();
        var otherAccountApp = Guid.NewGuid();
        var newApp = Guid.NewGuid();
        var retiringApp = Guid.NewGuid();

        var workspace = new ApplicationConnectorAccountRecipientAccessWorkspace(
            personId,
            DateTimeOffset.UtcNow,
            [
                Item(accountId, platformId, connectorId, assignedApp, "Active", "Aplicación asignada",
                    "Permiso observado"),
                Item(accountId, platformId, retiringConnectorId, retiringApp, "Retiring", "En retiro",
                    "Acceso en retiro"),
                Item(otherAccountId, platformId, connectorId, otherAccountApp, "Active", "Otra Cuenta",
                    "Permiso ajeno")
            ],
            [
                Expected(platformId, connectorId, assignedApp, "Aplicación asignada", "Permiso esperado"),
                Expected(platformId, connectorId, otherAccountApp, "Otra Cuenta", "Permiso ajeno"),
                Expected(platformId, connectorId, newApp, "Aplicación nueva", "Permiso nuevo"),
                Expected(platformId, retiringConnectorId, retiringApp, "En retiro", "Acceso en retiro"),
                Expected(Guid.NewGuid(), connectorId, Guid.NewGuid(), "Otra plataforma", "Otro permiso")
            ],
            false);

        var group = Assert.Single(AccountViewDetailProjection.Create(accountId, platformId, workspace));
        Assert.Equal(connectorId, group.ConnectorId);
        Assert.Equal("Conector", group.ConnectorName);
        Assert.Collection(group.Targets,
            assigned =>
            {
                Assert.Equal(assignedApp, assigned.Id);
                Assert.Equal(["Permiso observado"], assigned.AccessNames);
            },
            available =>
            {
                Assert.Equal(newApp, available.Id);
                Assert.Equal(["Permiso nuevo"], available.AccessNames);
            });
    }

    [Fact]
    public void ProjectionDoesNotInferConnectorsFromExpectedAccessWithoutActiveRecipients()
    {
        var platformId = Guid.NewGuid();
        var workspace = new ApplicationConnectorAccountRecipientAccessWorkspace(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            [],
            [Expected(platformId, Guid.NewGuid(), Guid.NewGuid(), "Sin Cuenta", "Permiso")],
            false);

        Assert.Empty(AccountViewDetailProjection.Create(Guid.NewGuid(), platformId, workspace));
    }

    private static ApplicationConnectorAccountRecipientAccessItem Item(
        Guid accountId,
        Guid platformId,
        Guid connectorId,
        Guid applicationId,
        string status,
        string applicationName,
        string accessName) =>
        new(
            accountId,
            "cuenta",
            applicationId,
            applicationName,
            connectorId,
            "COD",
            "Conector",
            platformId,
            "Plataforma",
            "Active",
            false,
            null,
            status,
            "Policy",
            0,
            [],
            [Access(accessName)],
            []);

    private static ApplicationConnectorAccountRecipientExpectedAccessItem Expected(
        Guid platformId,
        Guid connectorId,
        Guid applicationId,
        string applicationName,
        string accessName) =>
        new(
            platformId,
            "Plataforma",
            applicationId,
            applicationName,
            connectorId,
            "COD",
            "Conector",
            [Access(accessName)]);

    private static ApplicationConnectorAccountRecipientTechnicalAccessItem Access(string name) =>
        new("TechnicalPermission", Guid.NewGuid(), "PERM", name, true, true, false, "Missing", []);
}

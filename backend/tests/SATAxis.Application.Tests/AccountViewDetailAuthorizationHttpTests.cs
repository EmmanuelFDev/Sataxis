using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class AccountViewDetailAuthorizationHttpTests
{
    [Fact]
    public async Task PersonCurrentAccessReturnsOnlyStoredAccessForActiveRecipients()
    {
        var personId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var connectorId = Guid.NewGuid();
        var permissionId = Guid.NewGuid();
        var access = new ApplicationConnectorAccountRecipientTechnicalAccessItem(
            "TechnicalPermission", permissionId, "PERM", "Permiso", true, true, false,
            "Unknown", []);
        var recipient = new ApplicationConnectorAccountRecipientAccessItem(
            accountId, "jacosta", applicationId, "Portal", connectorId, "AD", "AD",
            Guid.NewGuid(), "Windows", "Active", false, null, "Active", "Manual", 0,
            [], [access], []);
        var service = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, WorkspaceRecipients>();
        ((WorkspaceRecipients)service).Workspace = new ApplicationConnectorAccountRecipientAccessWorkspace(
            personId, DateTimeOffset.UtcNow,
            [recipient, recipient with { Status = "Deleted" }], [], false);

        var response = await new PersonCurrentAccountAccessController(service).Get(personId, default);
        var rows = Assert.IsType<PersonCurrentAccountAccessItem[]>(Assert.IsType<OkObjectResult>(response).Value);
        var row = Assert.Single(rows);
        Assert.Equal(accountId, row.AccountId);
        Assert.Equal(applicationId, row.BusinessApplicationId);
        Assert.Equal(connectorId, row.ConnectorId);
        Assert.Equal(permissionId, row.AccessId);
        Assert.Equal("Unknown", row.Classification);
    }

    [Fact]
    public async Task AccountAndPersonAccessViewsAllowReadRolesAndRejectOtherCallersOverHttp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(AccountViewDetailController).Assembly);
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, HeaderRoleHandler>("Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddCatalogContractPermissions();
        builder.Services.AddSingleton(DispatchProxy.Create<IAccessCatalogPublicBoundaryService, EmptyAccountBoundary>());
        builder.Services.AddSingleton(DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, EmptyRecipients>());

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var path = $"/api/accounts/{Guid.NewGuid()}/viewdetail";

        foreach (var role in new[]
        {
            SysRoleCodes.SuperAdministrator,
            SysRoleCodes.IamAdministrator,
            SysRoleCodes.ReadOnlyUser,
            SysRoleCodes.Auditor
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Test-Role", role);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var unauthenticated = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        using var forbiddenRequest = new HttpRequestMessage(HttpMethod.Get, path);
        forbiddenRequest.Headers.Add("X-Test-Role", "SIN_ACCESO");
        using var forbidden = await client.SendAsync(forbiddenRequest);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var invalidIdRequest = new HttpRequestMessage(
            HttpMethod.Get, "/api/accounts/invalido/viewdetail");
        invalidIdRequest.Headers.Add("X-Test-Role", SysRoleCodes.ReadOnlyUser);
        using var invalidId = await client.SendAsync(invalidIdRequest);
        Assert.Equal(HttpStatusCode.BadRequest, invalidId.StatusCode);

        var recipientPermissions = typeof(PersonApplicationConnectorAccountRecipientsController)
            .GetCustomAttributes<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
            .OfType<ResourcePermissionRequirement>().SelectMany(requirement => requirement.AnyOf).ToArray();
        Assert.Contains(AccountPermissions.ReadRecipients, recipientPermissions);

        var currentAccessPath = $"/api/persons/{Guid.NewGuid()}/currentaccountaccess";
        foreach (var role in new[]
        {
            SysRoleCodes.SuperAdministrator,
            SysRoleCodes.IamAdministrator,
            SysRoleCodes.ReadOnlyUser,
            SysRoleCodes.Auditor
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentAccessPath);
            request.Headers.Add("X-Test-Role", role);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var currentAccessAnonymous = await client.GetAsync(currentAccessPath);
        Assert.Equal(HttpStatusCode.Unauthorized, currentAccessAnonymous.StatusCode);
        using var currentAccessForbiddenRequest = new HttpRequestMessage(HttpMethod.Get, currentAccessPath);
        currentAccessForbiddenRequest.Headers.Add("X-Test-Role", "SIN_ACCESO");
        using var currentAccessForbidden = await client.SendAsync(currentAccessForbiddenRequest);
        Assert.Equal(HttpStatusCode.Forbidden, currentAccessForbidden.StatusCode);

        using var currentAccessInvalidRequest = new HttpRequestMessage(
            HttpMethod.Get, "/api/persons/invalido/currentaccountaccess");
        currentAccessInvalidRequest.Headers.Add("X-Test-Role", SysRoleCodes.ReadOnlyUser);
        using var currentAccessInvalid = await client.SendAsync(currentAccessInvalidRequest);
        Assert.Equal(HttpStatusCode.BadRequest, currentAccessInvalid.StatusCode);
    }

    private sealed class HeaderRoleHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public HeaderRoleHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder) : base(options, logger, encoder) { }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "test"), new Claim(ClaimTypes.Role, role.ToString())],
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private class EmptyAccountBoundary : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IAccessCatalogPublicBoundaryService.GetAccountGovernedDetailAsync)
                ? Task.FromResult<AccountGovernedDetailStateDto?>(null)
                : throw new NotSupportedException(method?.Name);
    }

    private class EmptyRecipients : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IApplicationConnectorAccountRecipientAccessService.GetAsync)
                ? Task.FromResult(UseCaseResponse.NotFound())
                : throw new NotSupportedException(method?.Name);
    }

    private class WorkspaceRecipients : DispatchProxy
    {
        public ApplicationConnectorAccountRecipientAccessWorkspace? Workspace { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IApplicationConnectorAccountRecipientAccessService.GetAsync)
                ? Task.FromResult(UseCaseResponse.Ok(Workspace))
                : throw new NotSupportedException(method?.Name);
    }
}

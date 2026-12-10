using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SysUserSessionValidationTests
{
    [Theory]
    [InlineData("Internal", "Internal", "internal", true, true)]
    [InlineData("ActiveDirectory", "Internal", "ActiveDirectory", true, true)]
    [InlineData("Internal", "ExternalAd", "Internal", true, true)]
    [InlineData("ActiveDirectory", "Internal", "ActiveDirectory", false, false)]
    [InlineData("Internal", "ExternalAd", "Internal", false, false)]
    [InlineData("Internal", "Internal", "ActiveDirectory", true, false)]
    public async Task ValidatesTheCurrentSourceAndBothExternalSessionCasesWithoutLoadingTheUserCatalog(
        string source, string userType, string claimSource, bool revisionValid, bool accepted)
    {
        var state = new SysUserSessionState(27, Guid.NewGuid(), source, userType);
        var resolver = new Resolver { State = state };
        var external = new DirectorySession { Valid = revisionValid };
        using var services = new ServiceCollection().AddSingleton<ISysUserIdentityResolver>(resolver)
            .AddSingleton<IExternalDirectorySessionValidator>(external).BuildServiceProvider();
        using var abort = new CancellationTokenSource();
        var context = Context(services, state.PublicId.ToString(), claimSource, abort.Token);
        var claims = context.Principal!.Claims.ToArray();
        await SysUserSessionValidation.ValidateAsync(context);
        Assert.Equal(accepted, context.Result?.Failure is null);
        Assert.Equal(accepted ? state : null, context.HttpContext.Features.Get<SysUserSessionState>());
        Assert.Equal(claims, context.Principal.Claims);
        Assert.Equal(abort.Token, resolver.Token);
        var needsRevision = source == SysAuthenticationSources.ActiveDirectory || userType == SysUserTypes.ExternalAd;
        Assert.Equal(needsRevision && string.Equals(source, claimSource, StringComparison.OrdinalIgnoreCase) ? 1 : 0, external.Calls);
        if (external.Calls > 0)
        {
            Assert.Equal("revision-de-prueba", external.Revision);
            Assert.Equal(abort.Token, external.Token);
        }
        if (accepted)
        {
            await new CurrentSysUserResolutionMiddleware(_ => Task.CompletedTask).InvokeAsync(context.HttpContext, resolver);
            Assert.Equal(27L, context.HttpContext.Items[CurrentSysUserService.SysUserIdItemKey]);
            Assert.Equal(0, resolver.FallbackCalls);
        }
    }

    [Fact]
    public async Task RecoveryRevisionRejectsTokensIssuedBeforeRecovery()
    {
        var revision = Guid.NewGuid();
        var resolver = new Resolver { State = new(27, Guid.NewGuid(), "Internal", "Internal", revision) };
        using var services = new ServiceCollection().AddSingleton<ISysUserIdentityResolver>(resolver).BuildServiceProvider();
        foreach (var tokenRevision in new Guid?[] { null, Guid.NewGuid(), revision })
        {
            var context = Context(services, resolver.State.PublicId.ToString(), "Internal");
            if (tokenRevision is Guid value)
                ((ClaimsIdentity)context.Principal!.Identity!).AddClaim(new Claim(JwtTokenFactory.AdministrativeRecoveryRevisionClaim, value.ToString("D")));
            await SysUserSessionValidation.ValidateAsync(context);
            Assert.Equal(tokenRevision == revision, context.Result?.Failure is null);
        }
    }

    [Fact]
    public async Task RejectsAnInvalidSubjectAndAnUnavailableUserAndPropagatesCancellation()
    {
        var resolver = new Resolver();
        using var services = new ServiceCollection().AddSingleton<ISysUserIdentityResolver>(resolver).BuildServiceProvider();
        var malformed = Context(services, "incorrecto", "Internal");
        await SysUserSessionValidation.ValidateAsync(malformed);
        Assert.NotNull(malformed.Result?.Failure);
        Assert.Equal(0, resolver.ReadCalls);
        var absent = Context(services, Guid.NewGuid().ToString(), "Internal");
        await SysUserSessionValidation.ValidateAsync(absent);
        Assert.NotNull(absent.Result?.Failure);
        Assert.Null(absent.HttpContext.Features.Get<SysUserSessionState>());
        using var abort = new CancellationTokenSource();
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SysUserSessionValidation.ValidateAsync(
            Context(services, Guid.NewGuid().ToString(), "Internal", abort.Token)));
    }

    [Fact]
    public async Task DoesNotReuseTheResolvedIdWhenThePrincipalChanges()
    {
        var resolver = new Resolver { State = new(27, Guid.NewGuid(), "Internal", "Internal") };
        using var services = new ServiceCollection().AddSingleton<ISysUserIdentityResolver>(resolver).BuildServiceProvider();
        var first = Context(services, resolver.State.PublicId.ToString(), "Internal");
        await SysUserSessionValidation.ValidateAsync(first);
        var other = Guid.NewGuid();
        first.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, other.ToString())], "prueba"));
        await new CurrentSysUserResolutionMiddleware(_ => Task.CompletedTask).InvokeAsync(first.HttpContext, resolver);
        Assert.Equal(other, resolver.FallbackPublicId);
        Assert.Equal(1, resolver.FallbackCalls);
        Assert.Equal(81L, first.HttpContext.Items[CurrentSysUserService.SysUserIdItemKey]);
        Assert.Null(Context(services, other.ToString(), "Internal").HttpContext.Features.Get<SysUserSessionState>());
    }

    [LiveSqlServerFact]
    public async Task ReadsOnlySessionFieldsInOneCommandAndSeesDeactivationSourceChangesAndDeletionImmediately()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var user = new SysUser { Username = "sesion-prueba", IsActive = true,
            AuthenticationSource = SysAuthenticationSources.Internal, UserType = SysUserTypes.Internal };
        await using (var setup = fixture.CreateContext()) { setup.Add(user); await setup.SaveChangesAsync(); }
        var meter = new Reads();
        await using var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(meter).Options);
        var resolver = new SysUserIdentityResolver(read);
        var state = await resolver.ReadActiveSessionAsync(user.PublicId);
        Assert.Equal(new(user.Id, user.PublicId, "Internal", "Internal"), state);
        Assert.Single(meter.Commands);
        Assert.DoesNotContain("Password", meter.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SysRole", meter.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SysGroup", meter.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Empty(read.ChangeTracker.Entries());
        await using (var change = fixture.CreateContext())
            await change.SysUsers.Where(x => x.PublicId == user.PublicId).ExecuteUpdateAsync(x => x.SetProperty(v => v.IsActive, false));
        Assert.Null(await resolver.ReadActiveSessionAsync(user.PublicId));
        await using (var change = fixture.CreateContext())
            await change.SysUsers.Where(x => x.PublicId == user.PublicId).ExecuteUpdateAsync(x => x.SetProperty(v => v.IsActive, true)
                .SetProperty(v => v.AuthenticationSource, SysAuthenticationSources.ActiveDirectory).SetProperty(v => v.UserType, SysUserTypes.ExternalAd));
        Assert.Equal(new(user.Id, user.PublicId, SysAuthenticationSources.ActiveDirectory, SysUserTypes.ExternalAd), await resolver.ReadActiveSessionAsync(user.PublicId));
        await using (var change = fixture.CreateContext())
            await change.SysUsers.Where(x => x.PublicId == user.PublicId).ExecuteUpdateAsync(x => x.SetProperty(v => v.IsDeleted, true));
        Assert.Null(await resolver.ReadActiveSessionAsync(user.PublicId));
        Assert.Null(await resolver.ReadActiveSessionAsync(Guid.NewGuid()));
        Assert.Equal(5, meter.Commands.Count);
    }

    private static TokenValidatedContext Context(IServiceProvider services, string subject, string source, CancellationToken token = default)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, subject), new Claim("auth_source", source),
            new Claim("ad_revision", "revision-de-prueba"), new Claim(ClaimTypes.Role, SysRoleCodes.SuperAdministrator)
        ], "prueba"));
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = token, User = principal };
        return new(http, new AuthenticationScheme("Bearer", null, typeof(JwtBearerHandler)), new JwtBearerOptions()) { Principal = principal };
    }

    private sealed class Resolver : ISysUserIdentityResolver
    {
        internal SysUserSessionState? State { get; init; }
        internal int ReadCalls, FallbackCalls;
        internal CancellationToken Token;
        internal Guid FallbackPublicId;
        public Task<SysUserSessionState?> ReadActiveSessionAsync(Guid publicId, CancellationToken cancellationToken = default)
        { ReadCalls++; Token = cancellationToken; cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(State); }
        public Task<long?> ResolveActiveInternalIdAsync(Guid publicId, CancellationToken cancellationToken = default)
        { FallbackCalls++; FallbackPublicId = publicId; return Task.FromResult<long?>(81); }
    }

    private sealed class DirectorySession : IExternalDirectorySessionValidator
    {
        internal bool Valid;
        internal int Calls;
        internal string? Revision;
        internal CancellationToken Token;
        public Task<bool> IsValidAsync(string? revision, CancellationToken cancellationToken = default)
        { Calls++; Revision = revision; Token = cancellationToken; return Task.FromResult(Valid); }
    }

    private sealed class Reads : DbCommandInterceptor
    {
        internal List<string> Commands { get; } = [];
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        { Commands.Add(command.CommandText); return ValueTask.FromResult(result); }
    }
}

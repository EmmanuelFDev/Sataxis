using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task DirectModelChangeHttpSeparatesRetryPermissionsAndPersonalNotificationsBySession()
        => VerifyRetryPermissionsAsync(useDirectoryGroup: false);

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task DirectModelChangeHttpUsesCurrentMappedDirectoryGroupForRetry()
        => VerifyRetryPermissionsAsync(useDirectoryGroup: true);

    private static async Task VerifyRetryPermissionsAsync(bool useDirectoryGroup)
    {
        var jwt = new JwtOptions { Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
        var tokens = new JwtTokenFactory(Options.Create(jwt));
        await using var fixture = new PartialUpdateSqlFixture
        {
            ResolveCurrentSysUser = true,
            AdditionalControllers = [typeof(MyNotificationsController)],
            ConfigureServices = services =>
            {
                services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience, ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)),
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
                    };
                    options.Events = new JwtBearerEvents { OnTokenValidated = SysUserSessionValidation.ValidateAsync };
                });
                services.AddHttpContextAccessor();
                services.AddScoped<ICurrentSysUserService, CurrentSysUserService>();
                services.AddScoped<ISysUserIdentityResolver, SysUserIdentityResolver>();
                services.AddScoped<IExternalDirectorySessionValidator, ExternalDirectorySessionValidator>();
                services.AddScoped<IChangeTaskAuthorization, ChangeTaskAuthorization>();
                services.AddScoped<IAuditWriter>(provider => new AuditWriter(provider.GetRequiredService<SataxisDbContext>(),
                    provider.GetRequiredService<ICurrentSysUserService>(), NullLogger<AuditWriter>.Instance));
                services.AddScoped<IUserNotificationCenterService>(provider => new UserNotificationCenterService(
                    provider.GetRequiredService<SataxisDbContext>(), provider.GetRequiredService<ICurrentSysUserService>(),
                    provider.GetRequiredService<IAuditWriter>()));
            }
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, assignedRole, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var saved = await Service(db, requester).SaveGroupModelAsync(null,
            new("P200-HTTP", "Grupo para permisos HTTP", "", SysGroupSources.Internal, "", true)
            { SysUserIds = [requester.PublicId], SysRoleIds = [assignedRole.PublicId], OperationReason = TestOperationReason },
            null, default, localSubmissionKey: Guid.NewGuid());
        Assert.True(saved.Status == OperationStatus.Success, saved.Error);
        var request = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        var failed = await tasks.ApplyAtSaveAsync(request, (_, _) => throw new InvalidOperationException("Fallo de prueba HTTP"), default);
        Assert.Equal(ModelChangeRequestStatuses.Failed, failed.Status);
        var privateNotice = await db.UserNotifications.Where(x => x.RecipientSysUserId == requester.Id
            && x.Occurrence.SourceId == request.PublicId && x.Occurrence.Kind == "ProcessResult").Select(x => x.PublicId).SingleAsync();

        var operatorActor = await ChangeTaskTestActor.CreateAsync(db);
        var operatorUser = await db.SysUsers.SingleAsync(x => x.PublicId == operatorActor.SysUserPublicId);
        var role = await db.SysRoles.SingleAsync(x => x.Code == "CHANGE_TASK_DISPATCH_TEST");
        SysGroup? directoryGroup = null;
        if (useDirectoryGroup)
        {
            operatorUser.UserType = SysUserTypes.ExternalAd;
            operatorUser.AuthenticationSource = SysAuthenticationSources.ActiveDirectory;
            db.SysUserRoles.Remove(await db.SysUserRoles.SingleAsync(x => x.SysUserId == operatorUser.Id));
            directoryGroup = new SysGroup
            {
                Code = "P200_GRUPO_AD", Name = "Grupo de prueba AD", IsActive = true,
                GroupSource = SysGroupSources.ActiveDirectory, ExternalAccountName = "P200_OPERADORES_AD"
            };
            db.AddRange(directoryGroup,
                new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" },
                new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = Guid.NewGuid().ToString("D") });
            await db.SaveChangesAsync();
            db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = directoryGroup.Id, SysRoleId = role.Id });
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new AccessChangeTasksController(new AccessChangeTaskApplicationService(
            provider.GetRequiredService<SataxisDbContext>(), provider.GetRequiredService<ICurrentSysUserService>(),
            audit: provider.GetRequiredService<IAuditWriter>()), null!));
        using var requesterSession = OpenSession(requester, SysRoleCodes.SuperAdministrator);
        using var operatorSession = OpenSession(operatorUser, role.Code, directoryGroup?.ExternalAccountName);
        using var anonymous = new HttpClient { BaseAddress = fixture.Client.BaseAddress };

        var detail = $"/api/accesschangetasks/{request.PublicId:D}";
        var notice = $"/api/mynotifications/{privateNotice:D}";
        var retry = new RetryModelApplicationRequest(Convert.ToBase64String(failed.RowVersion), TestOperationReason);
        var batch = new ValidateRetryApplicationsRequest([new(request.PublicId, retry.RowVersion)], TestOperationReason);
        const string validate = "/api/accesschangetasks/retryapplication/validate";
        using (var unauthenticated = await anonymous.GetAsync(notice)) Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        using (var ownNotice = await requesterSession.GetAsync(notice)) Assert.Equal(HttpStatusCode.OK, ownNotice.StatusCode);
        using (var otherNotice = await operatorSession.GetAsync(notice)) Assert.Equal(HttpStatusCode.NotFound, otherNotice.StatusCode);

        foreach (var (view, dispatch, retryDispatch, expectedDetail) in new[]
        {
            (false, true, true, HttpStatusCode.Forbidden), (true, false, true, HttpStatusCode.OK), (true, true, false, HttpStatusCode.OK)
        })
        {
            await SetPermissionsAsync(view, dispatch, retryDispatch);
            using var read = await operatorSession.GetAsync(detail);
            using var denied = await operatorSession.PostAsJsonAsync(detail + "/retryapplication", retry);
            using var rejectedBatch = await operatorSession.PostAsJsonAsync(validate, batch);
            Assert.Equal(expectedDetail, read.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, rejectedBatch.StatusCode);
        }
        Assert.Equal(1, await db.ModelChangeAttempts.CountAsync());

        await SetPermissionsAsync(true, true, true);
        if (directoryGroup is not null)
        {
            using var nonMember = OpenSession(operatorUser, role.Code);
            using (var denied = await nonMember.PostAsJsonAsync(validate, batch))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

            directoryGroup.IsActive = false;
            await db.SaveChangesAsync();
            using (var denied = await operatorSession.PostAsJsonAsync(detail + "/retryapplication", retry))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(1, await db.ModelChangeAttempts.CountAsync());
            directoryGroup.IsActive = true;
            await db.SaveChangesAsync();
        }
        var item = Assert.Single(batch.Items);
        foreach (var (selection, expected) in new (RetryApplicationItem[], HttpStatusCode)[]
        {
            ([], HttpStatusCode.BadRequest),
            ([item, item], HttpStatusCode.BadRequest),
            ([item, item with { Id = Guid.NewGuid() }], HttpStatusCode.Conflict),
            ([item with { RowVersion = Convert.ToBase64String(new byte[8]) }], HttpStatusCode.Conflict)
        })
        {
            using var invalid = await operatorSession.PostAsJsonAsync(validate, batch with { Items = selection });
            Assert.Equal(expected, invalid.StatusCode);
        }
        Assert.Equal(1, await db.ModelChangeAttempts.CountAsync());
        using (var authorized = await operatorSession.PostAsJsonAsync(validate, batch)) Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        using (var applied = await operatorSession.PostAsJsonAsync(detail + "/retryapplication", retry))
        {
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
            Assert.Equal("Applied", (await applied.Content.ReadFromJsonAsync<AccessChangeTaskDto>())!.ApplicationStatus);
        }
        Assert.Equal(1, await db.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Equal(2, await db.ModelChangeAttempts.CountAsync());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        if (directoryGroup is not null)
        {
            await ExternalDirectoryConfiguration.InvalidateSessionsAsync(db, default);
            await db.SaveChangesAsync();
            using var invalidated = await operatorSession.GetAsync(detail);
            Assert.Equal(HttpStatusCode.Unauthorized, invalidated.StatusCode);
        }

        HttpClient OpenSession(SysUser user, string roleCode, string? directoryAccount = null)
        {
            var token = tokens.CreateToken(user, [roleCode],
                externalDirectoryRevision: user.UserType == SysUserTypes.ExternalAd ? "initial" : null,
                externalGroupAccountNames: directoryAccount is null ? [] : [directoryAccount]);
            return new HttpClient
            {
                BaseAddress = fixture.Client.BaseAddress,
                DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken) }
            };
        }

        async Task SetPermissionsAsync(bool view, bool dispatch, bool retryDispatch)
        {
            await ChangeTaskTestActor.SetPermissionsAsync(db, role.Id, view, dispatch, retryDispatch);
        }
    }
}

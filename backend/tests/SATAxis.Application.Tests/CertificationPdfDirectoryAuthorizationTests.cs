using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfDirectoryAuthorizationTests
{
    [Fact]
    public async Task PdfAccessUsesVerifiedGroupsAndCurrentLocalMapping()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"pdf-directory-{Guid.NewGuid():N}").Options);
        var user = new SysUser { Username = "pdf-ad", AuthenticationSource = SysAuthenticationSources.ActiveDirectory,
            UserType = SysUserTypes.ExternalAd, ExternalObjectId = Guid.NewGuid().ToString(), IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var group = new SysGroup { Code = "PDF-AD", Name = "Administradores PDF", GroupSource = SysGroupSources.ActiveDirectory,
            ExternalAccountName = "PDF-AD", IsActive = true };
        var report = new ReportRun { ReportCode = "CERT_RUN_DETAIL", RunNumber = "PDF-AD-1", Format = "PDF",
            ContentType = "application/pdf", CertificationRunPublicId = Guid.NewGuid(), IncludesRestrictedSections = true };
        db.AddRange(user, role, group, report); await db.SaveChangesAsync();
        db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var actor = new Actor(user.PublicId);
        var service = new ReportService(db, currentSysUser: actor);
        var query = new CertificationPdfReportRunQueryService(db, new DynamicEntityQueryOptions(), [], actor);
        Assert.NotNull(await service.GetRunAsync(report.PublicId));
        Assert.Single((await query.SearchAsync<ReportRunDynamicQueryDto>(new EntityGetManyDto())).Records);

        group.IsActive = false;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetRunAsync(report.PublicId));
        Assert.Empty((await query.SearchAsync<ReportRunDynamicQueryDto>(new EntityGetManyDto())).Records);

        group.IsActive = true;
        await db.SaveChangesAsync();
        Assert.NotNull(await service.GetRunAsync(report.PublicId));
        actor.ExternalGroupAccountNames = [];
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetRunAsync(report.PublicId));
        Assert.Empty((await query.SearchAsync<ReportRunDynamicQueryDto>(new EntityGetManyDto())).Records);
        await Assert.ThrowsAsync<DynamicEntityQueryException>(() => query.GetByIdAsync<ReportRunDynamicQueryDto>(report.PublicId.ToString(), new EntityGetSingleDto()));
    }

    private sealed class Actor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "pdf-ad";
        public IReadOnlyList<string> ExternalGroupAccountNames { get; set; } = ["PDF-AD"];
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => ""; public string CorrelationId => ""; public string RequestPath => ""; public string HttpMethod => "";
    }
}

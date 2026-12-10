using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class OrganizationDirectoryDeletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HistoricalActorsDoNotDisableUnitAndTypeDeletionFiltersInThePage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "directory-history", IsDeleted = true };
        var type = new OrganizationUnitType { Code = "VISIBLE", Name = "Tipo vigente" };
        var deletedType = new OrganizationUnitType { Code = "DELETED", Name = "Tipo eliminado", IsDeleted = true };
        db.AddRange(actor, type, deletedType);
        await db.SaveChangesAsync();
        var visible = new OrganizationUnit { Code = "DIRECTORY-LIVE", Name = "Unidad vigente", OrganizationUnitTypeId = type.Id,
            CreatedBySysUserId = actor.Id };
        var deleted = new OrganizationUnit { Code = "DIRECTORY-DELETED", Name = "Unidad eliminada", OrganizationUnitTypeId = type.Id,
            CreatedBySysUserId = actor.Id, IsDeleted = true };
        var hiddenByType = new OrganizationUnit { Code = "DIRECTORY-OLD-TYPE", Name = "Unidad con Tipo eliminado",
            OrganizationUnitTypeId = deletedType.Id, CreatedBySysUserId = actor.Id };
        db.AddRange(visible, deleted, hiddenByType);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new OrganizationDirectoryQueryService(new EfApplicationDataSession(db));

        var page = await service.SearchUnitsAsync(new PagedRequest(Search: "DIRECTORY-"));
        Assert.Equal(1, page.Total);
        var row = Assert.Single(page.Items);
        Assert.Equal(visible.PublicId, row.Id);
        Assert.Equal(actor.PublicId, row.CreatedBy);
        Assert.False(row.IsDeleted);
        Assert.Equal(visible.PublicId, Assert.Single(await service.GetUnitsAsync()).Id);

        var empty = await service.SearchUnitsAsync(new PagedRequest(Search: deleted.Code));
        Assert.Equal(0, empty.Total);
        Assert.Empty(empty.Items);
    }
}

using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Required", null, false)]
    [InlineData("Required", "Revisión humana", true)]
    [InlineData("Optional", null, true)]
    [InlineData("Hidden", null, true)]
    public async Task GeneralReasonModeAppliesToBothPolicyAdministrationFamilies(string mode, string? reason, bool allowed)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, _, _) = await SeedAsync(db);
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = mode });
        await db.SaveChangesAsync();
        var changes = Tasks(db, requester);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var access = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        var command = new SaveActionGovernancePolicyRequest("REASON-CM", "Política CM", nameof(Person), "Delete", "Governed", 0)
            { OperationReason = reason };

        if (!allowed)
        {
            await Assert.ThrowsAsync<ValidationException>(() => changes.CreateActionGovernancePolicyAsync(command));
            await Assert.ThrowsAsync<ValidationException>(() => access.CreateAsync(new() { Code = "REASON-PA", Name = "Política PA", AppliesToGrant = true },
                operationReason: reason));
            await using var untouched = fixture.CreateContext();
            Assert.False(await untouched.ActionGovernancePolicies.AnyAsync(x => x.Code == command.Code));
            Assert.False(await untouched.AccessGovernancePolicies.AnyAsync(x => x.Code == "REASON-PA"));
            return;
        }

        var cm = await changes.CreateActionGovernancePolicyAsync(command);
        var pa = await access.CreateAsync(new() { Code = "REASON-PA", Name = "Política PA", AppliesToGrant = true }, operationReason: reason);
        await changes.DeleteActionGovernancePolicyAsync(cm.Id, operationReason: reason);
        await access.DeleteByInternalIdAsync(pa.Id, operationReason: reason);
        await using var verified = fixture.CreateContext();
        var events = await verified.AuditLogs.Where(x => x.TargetEntityPublicId == cm.Id || x.TargetEntityPublicId == pa.PublicId).ToArrayAsync();
        Assert.Equal(4, events.Length);
        foreach (var item in events)
        {
            Assert.Equal(reason ?? string.Empty, item.Justification);
            Assert.DoesNotContain("\"operationReason\":", item.NewValuesJson, StringComparison.OrdinalIgnoreCase);
        }
        Assert.True((await verified.ActionGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == cm.Id)).IsDeleted);
        Assert.True((await verified.AccessGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == pa.PublicId)).IsDeleted);
    }
}

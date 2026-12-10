using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SharedPhysicalAccessRequirementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DifferentConnectorsKeepSharedPhysicalAccessButNotOtherRightsOrIdentityScopes()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code="PLT",Name="Prueba" };
        var app = new BusinessApplication { Code="APP",Name="Prueba" };
        db.AddRange(platform,app);await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code="CON",Name="Prueba",Type=TechnicalConnectionTypes.SqlServer,TechnicalPlatformId=platform.Id };
        var firstAccount = new Account { Username="primera",TechnicalPlatformId=platform.Id };
        var otherAccount = new Account { Username="segunda",TechnicalPlatformId=platform.Id };
        db.AddRange(connection,firstAccount,otherAccount);await db.SaveChangesAsync();
        var first = new Connector { Code="UNO",Name="Uno",TechnicalConnectionId=connection.Id };
        var other = new Connector { Code="DOS",Name="Dos",TechnicalConnectionId=connection.Id };
        var resource = new TechnicalAccessResource { Code="RES",TechnicalConnectionId=connection.Id,
            BusinessApplicationId=app.Id,ResourceType="Object",ExternalReference="dbo.Compartido" };
        db.AddRange(first,other,resource);await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId=firstAccount.Id,ConnectorId=first.Id,TechnicalConnectionId=connection.Id,
            ExternalAccountId="principal-estable",ExternalAccountIdType="SqlDatabasePrincipal",ExternalScope="base",ResolutionStatus="Verified" };
        var otherIdentity = new AccountTechnicalConnection { AccountId=otherAccount.Id,ConnectorId=other.Id,TechnicalConnectionId=connection.Id,
            ExternalAccountId=identity.ExternalAccountId,ExternalAccountIdType=identity.ExternalAccountIdType,ExternalScope=identity.ExternalScope,ResolutionStatus="Verified" };
        var permission = new TechnicalPermission { Code="P1",Name="Lectura",BusinessApplicationId=app.Id,ConnectorId=first.Id,
            TechnicalAccessResourceId=resource.Id,Action="SqlObjectGrant",AccessRight="SELECT" };
        var otherPermission = new TechnicalPermission { Code="P2",Name="Otra lectura",BusinessApplicationId=app.Id,ConnectorId=other.Id,
            TechnicalAccessResourceId=resource.Id,Action="SqlObjectGrant",AccessRight="SELECT" };
        db.AddRange(identity,otherIdentity,permission,otherPermission);await db.SaveChangesAsync();
        var assignment = new AccountTechnicalPermissionAssignment { AccountId=otherAccount.Id,TechnicalPermissionId=otherPermission.Id,DesiredState="Present" };
        db.Add(assignment);await db.SaveChangesAsync();
        var source = new AccountTechnicalPermissionAssignmentSource { AccountTechnicalPermissionAssignmentId=assignment.Id,
            SourceName="Segundo origen",SourceReference="otro",ValidFrom=DateTimeOffset.UtcNow.AddMinutes(-1) };
        db.Add(source);await db.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(db);
        Assert.False((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        // La barrera final también protege una tarea antigua que llegue directamente al ejecutor.
        var service = new AccessImpactService(db,null!,null!,null!);
        var method = typeof(AccessImpactService).GetMethod("ExecutePlatformAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var task = (Task<AccessImpactService.PlatformExecutionResult>)method.Invoke(service,
            [first,null,permission,firstAccount,null,"Revoke",new Dictionary<string,string>(),"",true,false,CancellationToken.None,null])!;
        var blocked = await task;
        Assert.False(blocked.Executed);Assert.False(blocked.Verified);Assert.Contains("otro origen",blocked.Message);
        otherPermission.AccessRight="UPDATE";await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        otherPermission.AccessRight="SELECT";otherIdentity.ExternalScope="otra-base";await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        identity.ResolutionEvidenceJson = """{"repositoryIdentity":"base-A","sourceIdentity":"tabla-1"}""";
        otherIdentity.ResolutionEvidenceJson = """{"continuity":{"sourceIdentity":"tabla-1","repositoryIdentity":"base-A"}}""";
        await db.SaveChangesAsync();
        Assert.False((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        otherIdentity.ResolutionEvidenceJson = """{"repositoryIdentity":"base-A","sourceIdentity":"tabla-2"}""";
        await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        otherIdentity.ResolutionEvidenceJson = """{"repositoryIdentity":"base-B","sourceIdentity":"tabla-1"}""";
        await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        otherIdentity.ExternalScope=identity.ExternalScope;otherIdentity.ExternalAccountId="otra-identidad";await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        otherIdentity.ExternalAccountId=identity.ExternalAccountId;source.ClosedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        Assert.True((await state.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        db.ChangeTracker.Clear();
        await using var persisted = fixture.CreateContext();
        Assert.True((await new TechnicalAccessAssignmentStateService(persisted)
            .EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);

        var sqlRole = new TechnicalRole { Code="SQL_ROL",Name="Mismo SELECT como Rol",BusinessApplicationId=app.Id,
            ConnectorId=other.Id,TechnicalAccessResourceId=resource.Id,MaterializationMode="PlatformEntitlement",
            Action="SqlObjectGrant",AccessRight="SELECT" };
        persisted.Add(sqlRole);await persisted.SaveChangesAsync();
        var sqlAssignment = new AccountTechnicalRoleAssignment { AccountId=otherAccount.Id,TechnicalRoleId=sqlRole.Id,DesiredState="Present" };
        persisted.Add(sqlAssignment);await persisted.SaveChangesAsync();
        var sqlSource = new AccountTechnicalRoleAssignmentSource { AccountTechnicalRoleAssignmentId=sqlAssignment.Id,
            SourceName="SELECT mediante Rol",SourceReference="sql-rol",ValidFrom=DateTimeOffset.UtcNow.AddMinutes(-1) };
        persisted.Add(sqlSource);await persisted.SaveChangesAsync();
        var sqlState = new TechnicalAccessAssignmentStateService(persisted);
        Assert.False((await sqlState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        sqlRole.AccessRight="UPDATE";await persisted.SaveChangesAsync();
        Assert.True((await sqlState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        sqlRole.AccessRight="SELECT";sqlSource.ClosedAt=DateTimeOffset.UtcNow;await persisted.SaveChangesAsync();

        var adConnection = await persisted.TechnicalConnections.SingleAsync(x => x.Id == connection.Id);
        adConnection.Type=TechnicalConnectionTypes.ActiveDirectoryLdap;
        var adPermission = await persisted.TechnicalPermissions.SingleAsync(x => x.Id == permission.Id);
        adPermission.AccessRight="";adPermission.Action="AdGroupMembership";
        var adResource = await persisted.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id);
        adResource.ResourceType="ActiveDirectoryGroup";adResource.ExternalReference="Grupo compartido";
        var physicalRole = new TechnicalRole { Code="ROL",Name="Mismo grupo como Rol",BusinessApplicationId=app.Id,
            Action="AdGroupMembership",ConnectorId=other.Id,TechnicalAccessResourceId=resource.Id,MaterializationMode=TechnicalRoleMaterializationModes.PlatformEntitlement };
        persisted.Add(physicalRole);await persisted.SaveChangesAsync();
        var roleAssignment = new AccountTechnicalRoleAssignment { AccountId=otherAccount.Id,TechnicalRoleId=physicalRole.Id,DesiredState="Present" };
        persisted.Add(roleAssignment);await persisted.SaveChangesAsync();
        var roleSource = new AccountTechnicalRoleAssignmentSource { AccountTechnicalRoleAssignmentId=roleAssignment.Id,
            SourceName="Rol de otro Conector",SourceReference="rol",ValidFrom=DateTimeOffset.UtcNow.AddMinutes(-1) };
        persisted.Add(roleSource);await persisted.SaveChangesAsync();
        var adState = new TechnicalAccessAssignmentStateService(persisted);
        Assert.False((await adState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        var adLinks = await persisted.AccountTechnicalConnections.OrderBy(x => x.AccountId).ToArrayAsync();
        foreach (var link in adLinks)
        {
            link.ExternalAccountIdType = "SID";
            link.ExternalAccountId = "S-1-5-21-195";
            link.ExternalScope = "revision-" + link.ConnectorId;
            link.ResolutionEvidenceJson = """{"objectGuid":"87654321-3210-4312-a876-000000000195"}""";
        }
        await persisted.SaveChangesAsync();
        Assert.False((await adState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        adLinks[1].ResolutionEvidenceJson = """{"objectGuid":"87654321-3210-4312-a876-000000000196"}""";
        await persisted.SaveChangesAsync();
        Assert.True((await adState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
        roleSource.ClosedAt=DateTimeOffset.UtcNow;await persisted.SaveChangesAsync();
        Assert.True((await adState.EvaluatePermissionRevocationAsync(firstAccount.Id,permission.Id,[])).PhysicalRevokeRequired);
    }
}

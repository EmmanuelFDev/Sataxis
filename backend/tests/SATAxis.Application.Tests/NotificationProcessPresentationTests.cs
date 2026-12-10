using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class NotificationProcessPresentationTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void ObsoleteCancellationRequiresAnExplicitOppositeScopeForTheSamePersonAccountAndTarget(bool role, bool grant)
    {
        var task = new AccessRemediationTask { PersonId=1, AccountId=2,
            TechnicalRoleId=role ? 3 : null, TechnicalPermissionId=role ? null : 3,
            RemediationType=grant ? "GovernedPermissionGrant" : "GovernedPermissionRevoke" };
        var scope = new PolicyAccessReconciliationScope([],role ? [3] : [],role ? [] : [3], AccountIds:[2],
            RemovedTechnicalRoleIds:grant && role ? [3] : [], RemovedTechnicalPermissionIds:grant && !role ? [3] : [],
            GrantTechnicalRoleIds:!grant && role ? [3] : [], GrantTechnicalPermissionIds:!grant && !role ? [3] : []);
        string Json(PolicyAccessReconciliationScope value) => new PolicyAccessReconciliationCheckpoint(nameof(Person),1,
            new Dictionary<long,PolicyAccessReconciliationScope> { [1]=value }).Write("{}");
        Assert.True(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,Json(scope)));
        if(grant) Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,Json(scope with {
            GrantTechnicalRoleIds=null,GrantTechnicalPermissionIds=null })));
        Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,Json(scope with { AccountIds=[9] })));
        Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,Json(scope with {
            GrantTechnicalRoleIds=[], GrantTechnicalPermissionIds=[], RemovedTechnicalRoleIds=[], RemovedTechnicalPermissionIds=[] })));
        Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,"{}"));
        Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,"{malformado"));
        task.PersonId=9;
        Assert.False(ObsoleteAccessCancellationQuery.IsOppositeCandidate(task,Json(scope)));
    }

    [Theory]
    [InlineData("Cancelled",0,false,true)] [InlineData("Cancelled",1,false,true)]
    [InlineData("Cancelled",1,true,false)] [InlineData("Running",0,false,false)]
    [InlineData("Failed",0,false,false)] [InlineData("Cancelled",2,null,false)]
    public void CancellationWithPossibleExternalEffectsOrActiveWorkDoesNotBecomeSuccess(string status,int attempts,bool? effects,bool expected)
    {
        var at=DateTimeOffset.UtcNow;
        var task=new AccessRemediationTask { Status="Cancelled" };
        var work=new ExecutionQueueItem { Status=status, Attempts=attempts, FinishedAt=at,
            CancelRequestedAt=at, ResultJson=effects.HasValue ? $"{{\"externalMutationStarted\":{effects.Value.ToString().ToLowerInvariant()}}}" : "{}" };
        Assert.Equal(expected,ObsoleteAccessCancellationQuery.HasSafeCancellation(task,[work],at));
        Assert.False(ObsoleteAccessCancellationQuery.HasSafeCancellation(task,[work],at.AddSeconds(-1)));
        work.FinishedAt=null;
        Assert.False(ObsoleteAccessCancellationQuery.HasSafeCancellation(task,[work],null));
    }

    [Theory]
    [InlineData("Activate","Completed","Ana Martínez quedó activa y la revisión de sus accesos finalizó.")]
    [InlineData("Deactivate","Failed","Ana Martínez quedó inactiva y la revisión de sus accesos finalizó con errores.")]
    [InlineData("Activate","Cancelled","Ana Martínez quedó activa y la revisión de sus accesos finalizó con tareas canceladas.")]
    public void BusinessSummaryIsShortAndKeepsGenuineIncidents(string operation,string outcome,string expected)
        => Assert.Equal(expected,NotificationProcessText.ForChange(nameof(Person),operation,"Ana Martínez",false,outcome,false));

    [Theory]
    [InlineData("Revisión de accesos: finalizada con cancelaciones - Ana Martínez","Revisión de accesos: finalizada - Ana Martínez")]
    [InlineData("Revisión de accesos: finalizada con cancelaciones: Ana Martínez","Revisión de accesos: finalizada: Ana Martínez")]
    [InlineData("Revisión de accesos: finalizada con cancelaciones — Ana Martínez","Revisión de accesos: finalizada — Ana Martínez")]
    [InlineData("Proceso: finalizado con cancelaciones","Proceso: finalizado")]
    [InlineData("Identidad «Con cancelaciones» activada: revisión de accesos finalizada con cancelaciones","Identidad «Con cancelaciones» activada: revisión de accesos finalizada")]
    public void CorrectedTitlePreservesTheBusinessReference(string title,string expected)
        => Assert.Equal(expected,NotificationProcessText.WithoutObsoleteCancellation(new() { Title=title,Reference="Ana Martínez" }));

    [Theory]
    [InlineData("scheduled","Traslado programado")]
    [InlineData("unapplied:Failed:1","No se pudo aplicar el traslado")]
    [InlineData("attention","La asignación requiere atención")]
    public void UnappliedOrScheduledOrganizationalChangesNeverClaimApplication(string phase,string title)
        => Assert.Equal(title,NotificationProcessText.Summary(new() { Kind="OrganizationalEvent",EventKey=$"org:{Guid.NewGuid():D}:{phase}",Title=title },
            null,new("Failed","Error","Error","")));

    [Theory]
    [InlineData("RegisteredRun")] [InlineData("Access")] [InlineData("LogicalAccountRequirement")]
    public void RegistrationAndHumanInterventionAreNotRewordedAsProcessCompletion(string source)
        => Assert.False(NotificationProcessText.Applies(new() { Kind="ProcessResult",SourceType=source }));

    [Theory]
    [InlineData("Cancelled")] [InlineData("Recovered")] [InlineData("Retrying")]
    public void FollowUpNeverReplacesTheOriginalFailureInTheBusinessSummary(string followUp)
    {
        var sourceId=Guid.NewGuid();
        var fact=new NotificationOccurrence { Kind="ProcessResult",SourceType="Catalog",ResourceType=nameof(Person),
            SourceId=sourceId,ResourceId=Guid.NewGuid(),
            EventKey=$"catalog:{sourceId:D}:result:Failed:1",Severity="Error",Reference="Ana Martínez" };
        var current=new NotificationEventStateDto(followUp,"Seguimiento","Success","") { ChangedAt=DateTimeOffset.UtcNow };
        Assert.Equal("Ana Martínez quedó activa y la revisión de sus accesos finalizó con errores.",
            NotificationProcessText.Summary(fact,new() { OperationType="Activate" },current));
    }

    [Fact]
    public void ConnectorQueriesDoNotClaimThatTheModelWasChanged()
        => Assert.Equal("El proceso finalizó.",NotificationProcessText.Summary(new() { SourceType="ConnectorProcess",Kind="ProcessResult" },
            new() { OperationType="Query" },new("Completed","Finalizado","Success","")));

    [Fact]
    public void OptionalDetailsKeepMetricsAndResolutionWithoutTheRemovedExplanation()
    {
        const string original="{\"Version\":1,\"Context\":{\"Operation\":\"Activar\"}}";
        var resolution=new NotificationAccessResolutionDto(Guid.NewGuid(),"Revocación anterior sin efecto.");
        var json=NotificationResultMetricsStorage.Capture(original,[new("Tareas de acceso",19,18,0,0,0,1,0)],[resolution],"Detalle conservado.");
        Assert.Equal(resolution,Assert.Single(NotificationResultMetricsStorage.ReadResolutions(json)));
        Assert.Equal(19,Assert.Single(NotificationResultMetricsStorage.Read(json)).Total);
        Assert.Equal("Detalle conservado.",NotificationResultMetricsStorage.ReadDetails(json));
        Assert.Contains("Activar",json);
        Assert.Equal("Detalle conservado.",NotificationProcessText.Details(NotificationProcessText.RemovedExplanation+" Detalle conservado."));
    }
}

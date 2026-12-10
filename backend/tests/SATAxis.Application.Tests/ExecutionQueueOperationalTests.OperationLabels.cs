using System.Reflection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Fact]
    public void PresentationCoversEveryRegisteredJobAndOperationCode()
    {
        var jobTypes = new[]
        {
            typeof(ExecutionQueueTypes), typeof(CertificationCampaignQueueJobTypes),
            typeof(TestDataQueueJobTypes), typeof(ExecutionQueueSystemJobTypes)
        }.SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);

        foreach (var code in jobTypes)
        {
            var label = ExecutionQueueOperationLabels.Resolve(code, "", "", "{}");
            Assert.False(string.IsNullOrWhiteSpace(label), $"Falta la acción del trabajo {code}.");
            Assert.NotEqual(code, label);
        }

        foreach (var code in ExecutionOperationTypes.All)
        {
            var label = ExecutionQueueOperationLabels.Resolve("", code, "", "{}");
            Assert.False(string.IsNullOrWhiteSpace(label), $"Falta la traducción de {code}.");
            Assert.NotEqual(code, label);
        }

        Assert.Null(ExecutionQueueOperationLabels.Resolve("UnknownJob", "UnknownOperation", "", "{}"));
        Assert.Equal("Consultar acceso sin modificarlo", ExecutionQueueOperationLabels.Resolve(
            ExecutionQueueTypes.AccessRemediationObservation, ExecutionOperationTypes.Query, "", "{}", "GovernedPermissionRevoke"));
    }

    [Fact]
    public async Task QueueListDetailAndTraceShareActionLabelsWithoutPublishingThePayload()
    {
        await using var db = CreateDatabase();
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ScheduledJob };
        var task = new AccessRemediationTask { TaskNumber = "TRA-PRESENTACION", RemediationType = "GovernedPermissionRevoke" };
        db.AddRange(parent, task);
        await db.SaveChangesAsync();

        var compound = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            OperationType = ExecutionOperationTypes.Schedule,
            EntityType = nameof(CertificationCampaign),
            ParentExecutionQueueItemId = parent.Id,
            PayloadJson = """
                {"operationTypes":["Schedule","Create"],"checkpoint":"interno"}
                """
        };
        var legacyAccess = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            ParentExecutionQueueItemId = parent.Id,
            PayloadJson = $$"""{"remediationTaskId":{{task.Id}}}"""
        };
        var reconciliation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            ParentExecutionQueueItemId = parent.Id,
            PayloadJson = """{"Operation":"ApplyPositionModel"}"""
        };
        db.AddRange(compound, legacyAccess, reconciliation);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var queue = new ExecutionQueueService(db);
        var listed = (await queue.ListAsync(new PagedRequest(1, 20))).Items.ToDictionary(row => row.PublicId);
        var trace = await new ExecutionQueueTraceService(db).GetAsync(parent.PublicId, "jobs");
        Assert.NotNull(trace);
        var traced = trace.Relations.Items.ToDictionary(row => row.Id);
        Assert.Equal("Programar · Campaña de certificación y crear Campaña de Certificación", listed[compound.PublicId].OperationLabel);
        Assert.Equal("Revocar Permiso Técnico", listed[legacyAccess.PublicId].OperationLabel);
        Assert.Equal("Aplicar modelo de Posición a la Identidad", listed[reconciliation.PublicId].OperationLabel);

        foreach (var item in new[] { compound, legacyAccess, reconciliation })
        {
            var detail = await queue.GetByInternalIdAsync(item.Id);
            Assert.NotNull(detail);
            var fromList = listed[item.PublicId];
            Assert.Equal("{}", fromList.PublicPayloadJson);
            Assert.Equal(detail.OperationLabel, fromList.OperationLabel);
            Assert.Equal(detail.OperationLabel, traced[item.PublicId].Label);
        }
    }
}

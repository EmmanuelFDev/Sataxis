using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Connectors;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionFailureClassifierTests
{
    [Theory]
    [InlineData(ExecutionQueueTypes.Notification)]
    [InlineData(ExecutionQueueTypes.ScheduledJob)]
    [InlineData(ExecutionQueueTypes.ConnectorRead)]
    [InlineData(ExecutionQueueTypes.ReportGeneration)]
    [InlineData("Report.Export")]
    public async Task RealHandlersReturnCommittedResultWithoutAnotherOperationalCallback(string operation)
    {
        var runtime = new PassiveQueueRuntime();
        var calls = 0;
        T Service<T>(object result) where T : class
        {
            var service = DispatchProxy.Create<T, CompletedOperation>();
            var proxy = (CompletedOperation)(object)service;
            proxy.Result = result;
            proxy.Commit = () => { calls++; runtime.Completed = true; };
            return service;
        }
        IExecutionQueueJobHandler handler = operation switch
        {
            ExecutionQueueTypes.Notification => new NotificationQueueJobHandler(Service<INotificationJobProcessor>(
                Task.FromResult(new NotificationJobResult(true, 1, "InApp", "Aviso", "Completed", null, "Registrado")))),
            ExecutionQueueTypes.ScheduledJob => new ScheduledJobQueueJobHandler(Service<IScheduledJobExecutionProcessor>(
                Task.FromResult(new ScheduledJobExecutionResult(true, 1, 1, "E-1", "REPORTE", "Completed")))),
            ExecutionQueueTypes.ConnectorRead => new ConnectorReadQueueJobHandler(Service<IConnectorCaptureService>(
                Task.FromResult<ConnectorRunSummaryDto?>(new(Guid.NewGuid(), "C-1", "Completed", 1, 1, 0, 0, "Capturado")))),
            "Report.Export" => new ReportGenerationQueueJobHandler(Service<IReportService>(Task.CompletedTask)),
            _ => new ReportGenerationQueueJobHandler(Service<IReportService>(
                Task.FromResult(new ReportRunDto(Guid.NewGuid(), "R-1", "REPORTE", "PDF", "Completed", "application/pdf", ""))))
        };
        var item = CreateQueueItem("{}") with
        {
            JobType = operation == "Report.Export" ? ExecutionQueueTypes.ReportGeneration : operation,
            PayloadJson = operation == ExecutionQueueTypes.ConnectorRead ? $"{{\"connectorId\":\"{Guid.NewGuid()}\"}}"
                : operation == "Report.Export" ? $"{{\"reportId\":\"{Guid.NewGuid()}\"}}" : "{}"
        };
        var result = await new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance).ProcessAsync(item, runtime, default);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(runtime.Completed);
        Assert.Equal(1, calls);
        Assert.DoesNotContain(runtime.Progress, value => value >= 85);
    }

    public class CompletedOperation : DispatchProxy
    {
        public object Result { get; set; } = null!;
        public Action Commit { get; set; } = null!;
        protected override object Invoke(MethodInfo? method, object?[]? args)
        { Commit(); return Result; }
    }
}

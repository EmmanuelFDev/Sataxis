using Microsoft.Extensions.DependencyInjection;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Composition root reutilizable y verificable del procesamiento batch.
/// </summary>
public static class WorkerQueueRegistration
{
    public static IServiceCollection AddSataxisWorkerQueueProcessing(
        this IServiceCollection services
    )
    {
        services.AddSingleton<PopulationPersonOperationExecutor>();
        services.AddSingleton<SATAxis.Application.Certification.ICertificationPdfRenderer, SATAxis.Worker.Reports.ChromiumCertificationPdfRenderer>();
        services.AddSingleton<SATAxis.Application.Abstractions.IHtmlReportPdfRenderer, SATAxis.Worker.Reports.ChromiumHtmlReportPdfRenderer>();
        services.AddScoped<IExecutionQueueJobDispatcher, ExecutionQueueJobDispatcher>();
        services.AddScoped<IExecutionQueueJobHandler, CertificationCampaignQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, ConnectorReadQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, TestDataQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, QueueSmokeTestJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, ReportGenerationQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, NotificationQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, ScheduledJobQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, AccessImpactQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, AccountRecipientRetentionReviewQueueJobHandler>();
        services.AddScoped<IExecutionQueueJobHandler, UnsupportedQueueJobHandler>();
        return services;
    }
}

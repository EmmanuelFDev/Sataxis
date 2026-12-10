using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

if (args.Length > 0 && args[0] == ManualWorkerRestart.CompletionArgument)
{
    Environment.ExitCode = await ManualWorkerRestart.RunCompletionAsync(args);
    return;
}

if (await SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyProcessHost.RunIfRequestedAsync(args)) return;

WorkerStartupDiagnostics.Record("Inicio del ejecutable");

var builder = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options => options.ServiceName = ManualWorkerRestart.ServiceName)
    .ConfigureServices((context, services) =>
    {
        services.AddSingleton<ICurrentSysUserService, WorkerCurrentSysUserService>();
        services.AddSingleton<IManualWorkerRestart, ManualWorkerRestart>();
        services.AddSingleton<WorkerFailureState>();
        services.AddSataxisInfrastructure(context.Configuration);
        services.AddSataxisWorkerQueueProcessing();
        services.AddHostedService<ExecutionQueueWorker>();
        services.AddHostedService<NotificationRetentionWorker>();
        services.AddHostedService<ReportViewRetentionWorker>();
        services.AddHostedService<DirectoryAuthorizationSessionRetentionWorker>();
    });

try
{
    using var host = builder.Build();
    var failureState = host.Services.GetRequiredService<WorkerFailureState>();
    WorkerStartupDiagnostics.Record("Host construido; conectando con Windows");
    await host.RunAsync();
    var failed = failureState.Failed;
    Environment.ExitCode = failed ? 1 : 0;
    WorkerStartupDiagnostics.Record(failed ? "Servicio finalizado por fallo; requiere inicio manual" : "Servicio finalizado", failed);
}
catch (Exception error)
{
    WorkerStartupDiagnostics.EnableEventLog();
    WorkerStartupDiagnostics.Record($"Fallo del host; requiere inicio manual. Tipo={error.GetType().Name}", failed: true);
    throw;
}

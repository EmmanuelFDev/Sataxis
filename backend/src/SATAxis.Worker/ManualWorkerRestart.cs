using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32.SafeHandles;

namespace SATAxis.Worker;

internal interface IManualWorkerRestart
{
    Task<IPreparedWorkerRestart> PrepareAsync(CancellationToken cancellationToken);
}

internal interface IPreparedWorkerRestart : IDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Una orden manual puntual; nunca se crea por una caída o un error de SQL.</summary>
internal sealed class ManualWorkerRestart : IManualWorkerRestart
{
    internal const string ServiceName = "SATAxisWorker";
    internal const string CompletionArgument = "--complete-manual-worker-restart";

    public async Task<IPreparedWorkerRestart> PrepareAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("El reinicio del servicio requiere Windows.");
        EnsureStartPermission();
        var prepared = new PreparedRestart();
        try
        {
            prepared.Start();
            await prepared.WaitUntilReadyAsync(cancellationToken);
            return prepared;
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
    }

    internal static async Task<int> RunCompletionAsync(string[] args)
    {
        WorkerStartupDiagnostics.EnableEventLog();
        try
        {
            if (!OperatingSystem.IsWindows() || args.Length != 5
                || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parentId)
                || !long.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var parentStart)
                || parentId <= 0 || parentId == Environment.ProcessId)
                throw new InvalidOperationException("La orden puntual de reinicio no es válida.");

            using var parent = Process.GetProcessById(parentId);
            if (parent.StartTime.ToUniversalTime().Ticks != parentStart)
                throw new InvalidOperationException("El proceso que solicitó el reinicio ya no corresponde a la orden.");
            EnsureStartPermission();
            using var authorization = new AnonymousPipeClientStream(PipeDirection.In, args[3]);
            using var confirmation = new AnonymousPipeClientStream(PipeDirection.Out, args[4]);
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var completed = await CompleteRequestedRestartAsync(authorization, confirmation,
                ct => parent.WaitForExitAsync(ct), StartServiceAsync, deadline.Token);
            if (completed) WorkerStartupDiagnostics.Record("Reinicio manual solicitado desde SATAxis completado");
            return 0;
        }
        catch (Exception error)
        {
            WorkerStartupDiagnostics.Record($"Falló el reinicio manual; requiere intervención. Tipo={error.GetType().Name}", failed: true);
            return 1;
        }
    }

    internal static async Task<bool> CompleteRequestedRestartAsync(
        Stream authorization, Stream confirmation,
        Func<CancellationToken, Task> waitForParent,
        Func<CancellationToken, Task> startService,
        CancellationToken ct)
    {
        await confirmation.WriteAsync(new byte[] { 1 }, ct);
        await confirmation.FlushAsync(ct);
        var command = new byte[1];
        // Sin confirmación explícita (incluido EOF por caída del padre), no reiniciar.
        if (await authorization.ReadAsync(command, ct) != 1 || command[0] != 1) return false;
        await confirmation.WriteAsync(new byte[] { 2 }, ct);
        await confirmation.FlushAsync(ct);
        await waitForParent(ct);
        ct.ThrowIfCancellationRequested();
        await startService(ct);
        return true;
    }

    private static async Task StartServiceAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var service = new ServiceController(ServiceName);
        // El padre ya terminó; esperar a que SCM termine de liberar su instancia.
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            service.Refresh();
            if (service.Status == ServiceControllerStatus.Running) return;
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start(); // Una sola petición. Un fallo posterior requiere intervención manual.
                break;
            }
            if (service.Status is not (ServiceControllerStatus.StopPending or ServiceControllerStatus.StartPending))
                throw new InvalidOperationException("El servicio cambió a un estado incompatible con el reinicio manual.");
            await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
        }
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            service.Refresh();
            if (service.Status == ServiceControllerStatus.Running) return;
            if (service.Status == ServiceControllerStatus.Stopped)
                throw new InvalidOperationException("Windows no pudo completar el arranque manual del Worker.");
            await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
        }
    }

    private static void EnsureStartPermission()
    {
        using var manager = OpenSCManager(null, null, 0x0001);
        if (manager.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo consultar el administrador de servicios.");
        using var service = OpenService(manager, ServiceName, 0x0014); // QUERY_STATUS | START, sólo este servicio.
        if (service.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "La identidad del Worker no puede iniciar su propio servicio. Repare la instalación.");
    }

    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenSCManagerW")]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenServiceW")]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string serviceName, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    private sealed class PreparedRestart : IPreparedWorkerRestart
    {
        private readonly AnonymousPipeServerStream _authorization = new(PipeDirection.Out, HandleInheritability.Inheritable);
        private readonly AnonymousPipeServerStream _confirmation = new(PipeDirection.In, HandleInheritability.Inheritable);
        private Process? _child;
        private bool _committed;

        internal void Start()
        {
            using var parent = Process.GetCurrentProcess();
            var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró el ejecutable del Worker.");
            var start = new ProcessStartInfo(processPath) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(ManualWorkerRestart).Assembly.Location);
            start.ArgumentList.Add(CompletionArgument);
            start.ArgumentList.Add(parent.Id.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(_authorization.GetClientHandleAsString());
            start.ArgumentList.Add(_confirmation.GetClientHandleAsString());
            _child = Process.Start(start) ?? throw new InvalidOperationException("No se pudo preparar el reinicio manual.");
            _authorization.DisposeLocalCopyOfClientHandle();
            _confirmation.DisposeLocalCopyOfClientHandle();
        }

        internal Task WaitUntilReadyAsync(CancellationToken ct) => ReadConfirmationAsync(1, ct);

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            await _authorization.WriteAsync(new byte[] { 1 }, deadline.Token);
            await _authorization.FlushAsync(deadline.Token);
            await ReadConfirmationAsync(2, deadline.Token);
            _committed = true;
        }

        private async Task ReadConfirmationAsync(byte expected, CancellationToken ct)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            var response = new byte[1];
            if (await _confirmation.ReadAsync(response, deadline.Token) != 1 || response[0] != expected)
                throw new InvalidOperationException("El proceso puntual de reinicio no confirmó la preparación.");
        }

        public void Dispose()
        {
            _authorization.Dispose();
            _confirmation.Dispose();
            if (!_committed && _child is not null)
            {
                try { if (!_child.HasExited) _child.Kill(); } catch (InvalidOperationException) { }
            }
            _child?.Dispose();
        }
    }
}

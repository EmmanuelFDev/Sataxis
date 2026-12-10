using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Sesión reutilizable para lotes de una ejecución. Cancelar o agotar el plazo termina el proceso.</summary>
public sealed class AccountNamePolicyProcess : IAsyncDisposable
{
    private static readonly SemaphoreSlim ProcessSlots = new(2, 2);
    private readonly SemaphoreSlim _requests = new(1, 1);
    private readonly Process _process;
    private readonly Task _drainErrors;
    private bool _disposed;
    private bool _terminated;

    private AccountNamePolicyProcess(Process process)
    {
        _process = process;
        _drainErrors = DrainErrorsAsync(process.StandardError);
    }

    private static async Task DrainErrorsAsync(TextReader reader)
    {
        var buffer = new char[1024];
        try { while (await reader.ReadAsync(buffer.AsMemory()) != 0) { } }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    public static async Task<AccountNamePolicyProcess> StartAsync(CancellationToken cancellationToken = default,
        string? entryAssemblyPath = null)
    {
        await ProcessSlots.WaitAsync(cancellationToken);
        try
        {
            var executable = Environment.ProcessPath ?? throw new AccountNamePolicyException("No se pudo localizar el ejecutable del evaluador.");
            var entry = entryAssemblyPath ?? Assembly.GetEntryAssembly()?.Location;
            var frameworkDependent = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
            if (entryAssemblyPath is not null)
            {
                executable = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
                frameworkDependent = true;
            }
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (frameworkDependent)
                start.ArgumentList.Add(!string.IsNullOrWhiteSpace(entry) ? entry : throw new AccountNamePolicyException("No se pudo localizar el módulo del evaluador."));
            start.ArgumentList.Add(AccountNamePolicyProcessHost.Argument);
            var environment = new Dictionary<string, string?>();
            foreach (var key in new[] { "SystemRoot", "WINDIR", "PATH", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64" })
                environment[key] = Environment.GetEnvironmentVariable(key);
            start.Environment.Clear();
            foreach (var pair in environment) if (pair.Value is not null) start.Environment[pair.Key] = pair.Value;
            start.Environment["DOTNET_GCHeapHardLimit"] = "10000000";
            var process = Process.Start(start) ?? throw new AccountNamePolicyException("No se pudo iniciar el evaluador aislado.");
            return new AccountNamePolicyProcess(process);
        }
        catch { ProcessSlots.Release(); throw; }
    }

    public async Task<IReadOnlyList<AccountNameEvaluationResult>> EvaluateAsync(AccountNameEvaluationRequest request,
        CancellationToken cancellationToken = default, TimeSpan? deadline = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _requests.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_terminated) throw new AccountNamePolicyException("La sesión del evaluador terminó; se requiere una nueva evaluación.");
            var message = JsonSerializer.Serialize(request);
            if (message.Length > AccountNamePolicyProcessHost.MaximumMessageLength)
                throw new AccountNamePolicyException("El lote supera el tamaño admitido para evaluación.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(deadline ?? TimeSpan.FromSeconds(10));
            try
            {
                await AccountNamePolicyProcessHost.WriteMessageAsync(_process.StandardInput, message, timeout.Token);
                var response = await AccountNamePolicyProcessHost.ReadMessageAsync(_process.StandardOutput, timeout.Token)
                    ?? throw new AccountNamePolicyException("El evaluador terminó sin resultados; la cobertura quedó incompleta.");
                var results = JsonSerializer.Deserialize<List<AccountNameEvaluationResult>>(response)
                    ?? throw new AccountNamePolicyException("El evaluador devolvió una respuesta inválida.");
                if (results.Count != request.Patterns.Count || results.Select(r => r.PatternIndex).Distinct().Count() != results.Count
                    || results.Any(r => r.PatternIndex < 0 || r.PatternIndex >= request.Patterns.Count
                        || r.MatchingAccountIndices is null || r.MatchingAccountIndices.Any(i => i < 0 || i >= request.AccountNames.Count)))
                    throw new AccountNamePolicyException("El evaluador devolvió una respuesta incompleta o inconsistente.");
                return results;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await TerminateAsync();
                throw new AccountNamePolicyException("El evaluador superó el tiempo total permitido y fue terminado; la cobertura quedó incompleta.");
            }
            catch
            {
                await TerminateAsync();
                throw;
            }
        }
        finally { _requests.Release(); }
    }

    private async Task TerminateAsync()
    {
        _terminated = true;
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        await _process.WaitForExitAsync();
        await _drainErrors;
    }

    public async ValueTask DisposeAsync()
    {
        await _requests.WaitAsync();
        try
        {
            if (_disposed) return;
            _disposed = true;
            try { await TerminateAsync(); }
            finally { _process.Dispose(); ProcessSlots.Release(); }
        }
        finally { _requests.Release(); }
    }
}

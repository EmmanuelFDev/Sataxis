using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Cliente del contrato local. No referencia ni carga SAP NCo en API/Worker.</summary>
public sealed class SapRoleClient(string? bridgePath = null, string? ncoDirectory = null, TimeSpan? timeout = null)
{
    private static readonly SemaphoreSlim Slots = new(2, 2);
    private readonly string _bridgePath = bridgePath ?? Path.Combine(AppContext.BaseDirectory, "SapBridge", "SATAxis.Sap.Bridge.exe");
    private readonly string _ncoDirectory = ncoDirectory ?? Path.Combine(AppContext.BaseDirectory, "SapNco");
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(30);

    public bool IsInstalled => Path.IsPathFullyQualified(_bridgePath) && File.Exists(_bridgePath);

    public Task<SapBridgeResponse> ProbeAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new() { Operation = SapBridgeProtocol.Probe }, cancellationToken);

    public Task<SapBridgeResponse> TestConnectionAsync(IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken = default) =>
        SendAsync(new() { Operation = SapBridgeProtocol.TestConnection, Connection = CreateSettings(configuration) }, cancellationToken);

    public Task<SapBridgeResponse> InspectCompatibilityAsync(IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken = default) =>
        SendAsync(new() { Operation = SapBridgeProtocol.InspectCompatibility, Connection = CreateSettings(configuration) }, cancellationToken);

    public Task<SapBridgeResponse> ReadUserRolesAsync(IReadOnlyDictionary<string, string> configuration, string accountName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accountName) || accountName.Length > 12)
            throw new ArgumentException("La Cuenta SAP debe contener entre uno y doce caracteres.", nameof(accountName));
        return SendAsync(new() { Operation = SapBridgeProtocol.ReadUserRoles, Connection = CreateSettings(configuration), AccountName = accountName }, cancellationToken);
    }

    public Task<SapBridgeResponse> PreviewUserRolesAsync(IReadOnlyDictionary<string, string> configuration, int limit = 20, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(limit), "La muestra SAP debe contener entre una y cincuenta cuentas.");
        return SendAsync(new() { Operation = SapBridgeProtocol.PreviewUserRoles, Connection = CreateSettings(configuration), Limit = limit }, cancellationToken);
    }

    public Task<SapBridgeResponse> ReadAccountInventoryAsync(IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken = default) =>
        SendAsync(new() { Operation = SapBridgeProtocol.ReadAccountNames, Connection = CreateSettings(configuration) }, cancellationToken);

    public Task<SapBridgeResponse> ReadRoleCatalogAsync(IReadOnlyDictionary<string, string> configuration, CancellationToken cancellationToken = default) =>
        SendAsync(new() { Operation = SapBridgeProtocol.ReadRoleCatalog, Connection = CreateSettings(configuration) }, cancellationToken);

    public Task<SapBridgeResponse> ReadUserRoleInventoryAsync(IReadOnlyDictionary<string, string> configuration, string accountName, CancellationToken cancellationToken = default)
    {
        if (!SapAccountInventoryValidation.IsValidName(accountName))
            throw new ArgumentException("El nombre de Cuenta SAP del inventario no es válido.", nameof(accountName));
        return SendAsync(new() { Operation = SapBridgeProtocol.ReadUserRoleInventory, Connection = CreateSettings(configuration), AccountName = accountName }, cancellationToken);
    }

    /// <summary>Lee el estado y prepara un cambio local; nunca transmite Grant/Revoke al auxiliar.</summary>
    public async Task<SapRoleChangePlan> PrepareRoleChangeAsync(IReadOnlyDictionary<string, string> configuration,
        SapRoleChangeRequest request, CancellationToken cancellationToken = default)
    {
        SapRoleChangePlanner.Validate(request);
        var read = await ReadUserRolesAsync(configuration, request.AccountName, cancellationToken);
        if (!read.Success)
            return new(request, false, false, read.ErrorCode, read.Message, Array.Empty<SapRoleAssignment>(), Array.Empty<SapRoleAssignment>())
            {
                TechnicalErrorType = read.TechnicalErrorType,
                Returns = Array.AsReadOnly(read.Returns)
            };
        var plan = SapRoleChangePlanner.Create(request, read);
        if (!plan.Success || !plan.RequiresChange) return plan;
        var catalog = await ReadRoleCatalogAsync(configuration, cancellationToken);
        if (!catalog.Success)
            return plan with { Success = false, RequiresChange = false, ErrorCode = catalog.ErrorCode,
                Message = "No se preparó la escritura: falta una lectura completa de composición PFCG.",
                TechnicalErrorType = catalog.TechnicalErrorType, Returns = Array.AsReadOnly(catalog.Returns) };
        if (plan.Request.Operation == "Grant" && !catalog.RoleNames!.Contains(plan.Request.RoleName, StringComparer.Ordinal))
            return plan with { Success = false, RequiresChange = false, ErrorCode = "RoleNotFound",
                Message = $"El rol SAP {plan.Request.RoleName} no existe en el catálogo actual. No se envió la asignación." };
        var error = SapRoleCompositionExpansion.Prepare(plan.Before.ToArray(), plan.After.ToArray(), catalog.RoleNames,
            catalog.CompositeRoleNames, catalog.RoleCompositions, out var expanded, out var fingerprint);
        return error == "" ? plan with { After = Array.AsReadOnly(expanded), CompositionFingerprint = fingerprint }
            : plan with { Success = false, RequiresChange = false, ErrorCode = error,
                Message = error == "AssignmentOriginChangeUnsupported"
                    ? "No se admite cambiar entre asignación directa y heredada con la misma vigencia en una sola escritura SAP. Se conservaron el rol compuesto y las asignaciones actuales."
                    : "La composición o la procedencia SAP no permite calcular un conjunto final inequívoco. No se preparó la escritura." };
    }

    internal static SapConnectionSettings CreateSettings(IReadOnlyDictionary<string, string> configuration)
    {
        var errors = SapRoleConnectionConfiguration.Validate(JsonSerializer.SerializeToElement(configuration)).ToArray();
        if (errors.Length > 0) throw new ArgumentException(string.Join(" ", errors.Select(e => e.ErrorMessage)));
        string Text(params string[] keys) => keys.Select(k => configuration.TryGetValue(k, out var value) ? value : "")
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
        var settings = new SapConnectionSettings
        {
            Mode = Text("sapConnectionMode").Trim() is "LoadBalanced" ? "LoadBalanced" : "Direct",
            ApplicationServer = Text("host", "destination", "sapDestination").Trim(), SystemNumber = Text("systemNumber").Trim(),
            MessageServer = Text("sapMessageServer").Trim(), SystemId = Text("sapSystemId").Trim().ToUpperInvariant(), LogonGroup = Text("sapLogonGroup").Trim(),
            MessageServerService = Text("sapMessageServerService").Trim(),
            Client = Text("client", "mandante").Trim(), Language = Text("language", "sapLanguage").Trim().ToUpperInvariant(),
            Username = Text("username", "user", "bindUser").Trim(), Password = Text("password", "bindPassword")
        };
        if (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrEmpty(settings.Password))
            throw new ArgumentException("Falta la cuenta técnica o su contraseña protegida para RFC SAP.");
        return settings;
    }

    // Sólo el coordinador con exclusión SQL puede invocar esta operación en el producto.
    internal Task<SapBridgeResponse> ApplyUserRolesAsync(IReadOnlyDictionary<string, string> configuration, SapRoleChangePlan plan, CancellationToken cancellationToken)
    {
        if (!plan.Success || !plan.RequiresChange) throw new ArgumentException("La escritura requiere una propuesta válida con cambios.");
        return SendAsync(new()
        {
            Operation = SapBridgeProtocol.ApplyUserRoles, Connection = CreateSettings(configuration), AccountName = plan.Request.AccountName,
            ExpectedRoles = plan.Before.ToArray(), ProposedRoles = plan.After.ToArray(),
            ExpectedCompositionFingerprint = plan.CompositionFingerprint.Length == 0 ? null : plan.CompositionFingerprint
        }, cancellationToken);
    }

    internal async Task<SapBridgeResponse> SendAsync(SapBridgeRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await SendCoreAsync(request, cancellationToken);
            EnsureFailureDiagnostic(request, response);
            return response;
        }
        catch (SapBridgeCleanupException error)
        {
            var mutationPossible = request.Operation == SapBridgeProtocol.ApplyUserRoles;
            var failure = Failure(request, mutationPossible ? "OutcomeUncertain" : "ResourceCleanupFailed",
                "No se confirmó el cierre del auxiliar SAP. Revisar los recursos antes de repetir la operación.");
            failure.MutationPossible = mutationPossible;
            failure.TechnicalErrorType = error.GetType().FullName ?? "";
            EnsureFailureDiagnostic(request, failure);
            return failure;
        }
        finally { if (request.Connection is not null) request.Connection.Password = ""; }
    }

    private async Task<SapBridgeResponse> SendCoreAsync(SapBridgeRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SapBridgeProtocol.IsSupportedOperation(request.Operation))
            throw new ArgumentException("La operación solicitada al auxiliar SAP no está admitida.");
        if (!IsInstalled) return Failure(request, "BridgeUnavailable", "Falta el auxiliar SAP. Configure SATAxis:Sap:BridgePath con su ejecutable instalado.");
        if (!Path.IsPathFullyQualified(_ncoDirectory)) return Failure(request, "DependencyUnavailable", "La carpeta administrada de NCo debe tener una ruta absoluta.");
        request.RequestId = Guid.NewGuid().ToString("N");
        request.ProtocolVersion = SapBridgeProtocol.Version;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var acquired = false;
        Process? process = null;
        SapBridgeProcessJob? job = null;
        Task? errors = null;
        Task? exit = null;
        Task<SapBridgeResponse>? exchange = null;
        var mutationPossible = false;
        SapBridgeResponse AttemptFailure(string code, string message, string technicalErrorType = "")
        {
            var failure = Failure(request, mutationPossible ? "OutcomeUncertain" : code, mutationPossible
                ? "La escritura SAP pudo producir efectos. No reintentar ni restaurar automáticamente; verificar el estado actual." : message);
            failure.MutationPossible = mutationPossible;
            failure.TechnicalErrorType = technicalErrorType;
            return failure;
        }
        try
        {
            await Slots.WaitAsync(deadline.Token);
            acquired = true;
            var start = new ProcessStartInfo(_bridgePath)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(_bridgePath)!
            };
            // No heredar configuración ni secretos de API/Worker; no pasar credenciales en argumentos o entorno.
            start.Environment.Clear();
            foreach (var key in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64" })
                if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
            start.Environment["PATH"] = _ncoDirectory + Path.PathSeparator + Environment.GetFolderPath(Environment.SpecialFolder.System);
            start.Environment[SapBridgeProtocol.NcoDirectoryEnvironmentVariable] = _ncoDirectory;
            job = new SapBridgeProcessJob();
            process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar el auxiliar SAP.");
            // Antes de transmitir la credencial o permitir cualquier RFC. Sin aislamiento, no se envía.
            job.Attach(process);
            exit = WaitForExitAndCloseDescendantsAsync(process, job, deadline.Token);
            mutationPossible = request.Operation == SapBridgeProtocol.ApplyUserRoles;
            errors = DrainErrorsAsync(process.StandardError.BaseStream, deadline.Token);
            exchange = ExchangeAsync(process, request, deadline.Token);
            // Un exceso de stderr también debe terminar el proceso sin esperar una respuesta.
            var first = await Task.WhenAny(exchange, errors, exit).WaitAsync(deadline.Token);
            if (first == errors) await errors;
            if (first == exit) await exit;
            var response = await exchange.WaitAsync(deadline.Token);
            await exit;
            await errors;
            if (process.ExitCode != 0 || !IsValidResponse(request, response))
                return AttemptFailure("InvalidResponse", "El auxiliar SAP devolvió un resultado incompleto o incompatible.");
            response.Message = ExternalOperationErrorRedactor.Redact(response.Message, new[] { request.Connection?.Password ?? "" });
            if (response.Diagnostic is { } diagnostic)
            {
                string Clean(string value) => SapDiagnosticSanitizer.Clean(value, request.Connection?.Password ?? "", request.Connection?.Username ?? "");
                diagnostic.Message = Clean(diagnostic.Message); diagnostic.NativeCode = Clean(diagnostic.NativeCode);
                diagnostic.Operation = Clean(diagnostic.Operation); diagnostic.RfcName = Clean(diagnostic.RfcName);
                diagnostic.Phase = Clean(diagnostic.Phase); diagnostic.TableName = Clean(diagnostic.TableName);
                diagnostic.TechnicalErrorType = Clean(diagnostic.TechnicalErrorType);
            }
            foreach (var message in response.Returns)
                message.Message = SapDiagnosticSanitizer.Clean(message.Message, request.Connection?.Password ?? "", request.Connection?.Username ?? "");
            if (response.Compatibility is { } report)
                foreach (var check in report.Checks)
                    check.Message = ExternalOperationErrorRedactor.Redact(check.Message, new[] { request.Connection?.Password ?? "" });
            return response;
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            return AttemptFailure("Timeout", "El auxiliar SAP superó el tiempo permitido. La operación no se reintenta automáticamente.", error.GetType().FullName ?? "");
        }
        catch (OperationCanceledException error) when (mutationPossible)
        {
            return AttemptFailure("Cancelled", "Se canceló la espera de respuesta SAP.", error.GetType().FullName ?? "");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or SerializationException or InvalidOperationException or Win32Exception or ArgumentException)
        {
            return AttemptFailure("BridgeFailed", "No se pudo completar el intercambio con el auxiliar SAP.", error.GetType().FullName ?? "");
        }
        finally
        {
            try
            {
                job?.Dispose();
                if (process is not null)
                {
                    try
                    {
                        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
                        {
                            // El cierre del Job puede haberlo terminado entre HasExited y Kill.
                            if (!process.HasExited) throw;
                        }
                        if (!process.WaitForExit(5000))
                            throw new TimeoutException("El auxiliar SAP no confirmó su cierre dentro del plazo.");
                    }
                    catch (Exception error) when (error is TimeoutException or InvalidOperationException or Win32Exception)
                    { throw new SapBridgeCleanupException(error); }
                    finally
                    {
                        deadline.Cancel();
                        try { CloseRedirectedStreams(process); }
                        finally
                        {
                            process.Dispose();
                            if (errors is not null) await ObserveCleanupAsync(errors);
                            if (exchange is not null) await ObserveCleanupAsync(exchange);
                            if (exit is not null) await ObserveCleanupAsync(exit);
                        }
                    }
                }
            }
            finally
            {
                if (acquired) Slots.Release();
            }
        }
    }

    private static async Task WaitForExitAndCloseDescendantsAsync(Process process, SapBridgeProcessJob job, CancellationToken token)
    {
        // En .NET 8.0.27 se midió un handle retenido por WaitForExitAsync incluso con Dispose.
        // Esta espera no registra callbacks nativos y sigue siendo cancelable, sin ocupar un hilo.
        while (!process.HasExited) await Task.Delay(25, token);
        // Un descendiente puede heredar los pipes. Cerrarlo al salir el auxiliar permite observar EOF.
        job.Dispose();
    }

    private static void CloseRedirectedStreams(Process process)
    {
        // Process.Dispose no cierra los streams que el consumidor obtuvo por estas propiedades.
        // Intentar los tres cierres aunque uno falle; no dejar su liberación al GC.
        try
        {
            try { process.StandardInput.Dispose(); }
            finally
            {
                try { process.StandardOutput.Dispose(); }
                finally { process.StandardError.Dispose(); }
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { throw new SapBridgeCleanupException(error); }
    }

    private static async Task ObserveCleanupAsync(Task pending)
    {
        // Observar también una falla tardía, sin bloquear la liberación del cupo del auxiliar.
        _ = pending.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception error) when (error is IOException or InvalidDataException or SerializationException or OperationCanceledException or ObjectDisposedException or TimeoutException or InvalidOperationException or Win32Exception) { }
    }

    private static async Task<SapBridgeResponse> ExchangeAsync(Process process, SapBridgeRequest request, CancellationToken cancellationToken)
    {
        await SapBridgeProtocol.WriteAsync(process.StandardInput.BaseStream, request, cancellationToken);
        process.StandardInput.Close();
        var response = await SapBridgeProtocol.ReadAsync<SapBridgeResponse>(process.StandardOutput.BaseStream, cancellationToken);
        if (await process.StandardOutput.BaseStream.ReadAsync(new byte[1], cancellationToken) != 0)
            throw new InvalidDataException("El auxiliar SAP devolvió datos fuera del contrato.");
        return response;
    }

    private static async Task DrainErrorsAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024];
        var count = 0;
        int read;
        try
        {
            while ((read = await stream.ReadAsync(buffer, cancellationToken)) != 0)
            {
                count += read;
                if (count > 32768) throw new InvalidDataException("El auxiliar SAP produjo demasiada salida de diagnóstico.");
            }
        }
        finally { Array.Clear(buffer); }
    }

    private static bool IsValidResponse(SapBridgeRequest request, SapBridgeResponse response) =>
        response.ProtocolVersion == SapBridgeProtocol.Version && response.RequestId == request.RequestId && response.Operation == request.Operation
        && response.Roles is not null && response.Accounts is not null && response.Returns is not null && response.Message is not null
        && (request.Operation == SapBridgeProtocol.InspectCompatibility
            ? response.Compatibility is null ? !response.Success && !string.IsNullOrEmpty(response.ErrorCode)
                : SapCompatibilityReport.IsValid(response.Compatibility)
                    && response.NcoLoaded && response.ConnectionVerified
                    && response.Success == response.Compatibility.Checks.All(x => x.Passed)
                    && (response.Success || response.ErrorCode == "CompatibilityPrerequisiteFailed")
                    && response.Roles.Length == 0 && string.IsNullOrEmpty(response.AccountName)
            : response.Compatibility is null)
        && (request.Operation == SapBridgeProtocol.ReadAccountNames && response.Success
            ? response.AccountInventoryComplete && SapAccountInventoryValidation.IsValid(response.AccountNames) && response.Roles.Length == 0
            : !response.AccountInventoryComplete && response.AccountNames is null or { Length: 0 })
        && (request.Operation == SapBridgeProtocol.ReadRoleCatalog && response.Success
            ? response.RoleCatalogComplete && SapRoleCatalogValidation.IsValid(response.RoleNames) && response.Roles.Length == 0
                && string.IsNullOrEmpty(response.AccountName) && response.RoleCompositionComplete
                && SapRoleCatalogValidation.IsValidComposition(response.RoleNames, response.CompositeRoleNames, response.RoleCompositions)
            : !response.RoleCatalogComplete && response.RoleNames is null or { Length: 0 }
                && !response.RoleCompositionComplete && response.CompositeRoleNames is null or { Length: 0 }
                && response.RoleCompositions is null or { Length: 0 })
        && (request.Operation == SapBridgeProtocol.ReadUserRoleInventory && response.Success
            ? response.AssignmentOriginsComplete && SapRoleInventoryReadValidation.HasConsistentOrigins(response.Roles, response.AssignmentOrigins)
            : !response.AssignmentOriginsComplete && response.AssignmentOrigins is null or { Length: 0 })
        && (request.Operation == SapBridgeProtocol.ApplyUserRoles
            ? response.Roles.Length == 0 && (!response.Success || response.MutationPossible && response.AccountName == request.AccountName)
            : !response.MutationPossible)
        && (!response.Success || (response.NcoLoaded && string.IsNullOrEmpty(response.ErrorCode)
            && (request.Operation == SapBridgeProtocol.Probe ? !response.ConnectionVerified : response.ConnectionVerified)
            && (request.Operation is not (SapBridgeProtocol.ReadUserRoles or SapBridgeProtocol.ReadUserRoleInventory) || response.AccountName == request.AccountName)))
        && (!response.Success || (request.Operation == SapBridgeProtocol.ReadUserRoleInventory
            ? response.Returns.All(SapRoleInventoryReadValidation.IsAcceptedReturn)
            : response.Returns.All(r => r is not null && r.Type is "S" or "I" or "")))
        && SapRoleAssignmentValidation.IsValidSet(response.Roles)
        && response.Accounts.All(account => account is not null && !string.IsNullOrWhiteSpace(account.AccountName)
            && account.AccountName.Length <= 12 && !account.AccountName.Any(char.IsControl)
            && SapRoleAssignmentValidation.IsValidSet(account.Roles))
        && response.Accounts.Select(account => account.AccountName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == response.Accounts.Length
        && (request.Operation == SapBridgeProtocol.PreviewUserRoles
            ? response.Roles.Length == 0 && response.Accounts.Length <= request.Limit
            : response.Accounts.Length == 0)
        && (response.Success || response.Roles.Length == 0 && response.Accounts.Length == 0);

    private static void EnsureFailureDiagnostic(SapBridgeRequest request, SapBridgeResponse response)
    {
        if (response.Success || response.Diagnostic is not null) return;
        string Clean(string value) => SapDiagnosticSanitizer.Clean(value, request.Connection?.Password ?? "", request.Connection?.Username ?? "");
        response.Diagnostic = new SapFailureDiagnostic
        {
            Operation = SapBridgeProtocol.OperationLabel(request.Operation), RfcName = "",
            Phase = response.ErrorCode == "ResourceCleanupFailed" ? "Cerrar auxiliar SAP"
                : "Intercambiar solicitud y respuesta con el auxiliar SAP",
            NativeCode = Clean(response.ErrorCode), Message = Clean(response.Message), TechnicalErrorType = Clean(response.TechnicalErrorType)
        };
    }

    private static SapBridgeResponse Failure(SapBridgeRequest request, string code, string message) => new()
    {
        RequestId = request.RequestId, Operation = request.Operation, ErrorCode = code, Message = message
    };
}

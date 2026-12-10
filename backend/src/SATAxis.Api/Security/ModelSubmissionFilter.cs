using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Api.Security;

/// <summary>La comparación se hace tras autorizar la ruta y antes de reservar un alta o evaluar un PATCH repetido.</summary>
public sealed class ModelSubmissionFilter : IAsyncResourceFilter, IAsyncActionFilter
{
    private static readonly object SubmissionKey = new();

    private sealed record Submission(Guid Key, byte[] Digest, IDataProtector Protector);
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var request = http.Request;

        async Task ExecuteAsync()
        {
            var result = await next();
            if (result.Exception is not null || http.Response.StatusCode is < 200 or >= 300
                || http.Items[CurrentSysUserService.LocalSubmission] is not string type
                || http.RequestServices.GetService<GovernedOperationsRealtimeNotifier>() is not { } realtime)
                return;

            // El identificador de una ficha local nunca es un identificador de cola.
            var changes = new List<GovernedOperationRealtimeChangeDto>
            {
                GovernedOperationRealtimeChangeDto.ListComposition("AccessChangeTask")
            };
            if (GovernedRealtimeEntityTypes.TryNormalize(type, out var entity))
                changes.Add(GovernedOperationRealtimeChangeDto.ListComposition(entity));
            await realtime.PublishAsync(changes, http.RequestAborted);
        }

        if (context.ActionDescriptor.RouteValues["controller"] is not ("SysUsers" or "SysRoles" or "SysGroups"
                or "SysUserRoles" or "SysUserGroups" or "SysGroupRoles" or "BusinessProcesses" or "CostCenters"
                or "OrganizationUnitTypes" or "Companies" or "MatrixGroups" or "MatrixTemplates" or "SecurityMatrices"
                or "SoDRules" or "Reports" or "ScheduledJobs" or "ActionGovernancePolicies" or "AccessGovernancePolicies"
                or "AccessChangeTasks" or "TechnicalPlatforms" or "CertificationCampaignOperations" or "CertificationWorkbench"
                or "Connectors" or "ConnectorsOperational" or "TechnicalConnections" or "TechnicalAccessModels"
                or "BusinessApplications" or "Positions" or "LaborRoles" or "AgileEnterprise" or "AgileGovernance"
                or "Persons" or "AccessDeviations" or "PersonApplicationConnectorAccountRecipients" or "OrganizationTreeAdmin")
            || request.Method is not ("POST" or "PUT" or "PATCH" or "DELETE")
            || !request.Headers.TryGetValue("Idempotency-Key", out var header)
            || http.User.Identity?.IsAuthenticated != true || request.HasFormContentType)
        {
            await ExecuteAsync();
            return;
        }
        if (header.Count != 1 || !Guid.TryParseExact(header[0], "D", out var key) || key == Guid.Empty)
        {
            context.Result = new BadRequestObjectResult(new { error = "La clave de envío debe ser un identificador válido." });
            return;
        }

        var ct = http.RequestAborted;
        string? json = null;
        if (request.HasJsonContentType() && request.ContentLength != 0)
        {
            request.EnableBuffering();
            try
            {
                request.Body.Position = 0;
                using var reader = new StreamReader(request.Body, leaveOpen: true);
                json = await reader.ReadToEndAsync(ct);
            }
            finally { request.Body.Position = 0; }
        }
        var digest = ModelSubmissionIntent.Compute(key, request.Method, request.Path.ToString() + request.QueryString.ToString(), json);
        var protector = http.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("SATAxis.ModelSubmission.v1");
        var tasks = http.RequestServices.GetRequiredService<IAccessChangeTaskApplicationService>();
        var submission = new Submission(key, digest, protector);
        var previous = await tasks.FindSubmissionAsync(key, ct);
        if (previous is null)
        {
            // Guardar sólo el resumen protegido. El cuerpo puede contener credenciales.
            http.Items[CurrentSysUserService.ProofKey] = Convert.ToBase64String(protector.Protect(digest));
            http.Items[SubmissionKey] = submission;
            await ExecuteAsync();
            return;
        }
        context.Result = Replay(http, submission, previous);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var result = await next();
        var http = context.HttpContext;
        if (http.Items[SubmissionKey] is not Submission submission || http.RequestAborted.IsCancellationRequested
            || http.Response.HasStarted || result.Exception is UnauthorizedAccessException
            || result.Exception is null && result.Result is not IStatusCodeActionResult { StatusCode: 400 or 404 or 409 or 422 })
            return;

        // Otra llamada puede confirmar la ficha entre la lectura inicial y la
        // validación de este guardado. Recuperar ese comprobante antes de responder.
        var tasks = http.RequestServices.GetRequiredService<IAccessChangeTaskApplicationService>();
        var previous = await tasks.FindSubmissionAsync(submission.Key, http.RequestAborted);
        if (previous is null) return;

        result.ExceptionHandled = true;
        result.Result = Replay(http, submission, previous);
    }

    private static IActionResult Replay(HttpContext http, Submission submission, ModelSubmissionReceipt previous)
    {
        var matches = false;
        try
        {
            matches = previous.Proof is not null && CryptographicOperations.FixedTimeEquals(submission.Protector.Unprotect(
                Convert.FromBase64String(previous.Proof)), submission.Digest);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Si faltan claves de protección, conservar el envío previo y evitar una segunda escritura.
        }

        if (!matches)
            return new ConflictObjectResult(new { error = "La clave de envío ya fue utilizada. Consulte la solicitud original." });

        http.Response.Headers["Idempotency-Key"] = submission.Key.ToString("D");
        http.Response.Headers["Idempotency-Replayed"] = "true";
        return new OkObjectResult(previous);
    }
}

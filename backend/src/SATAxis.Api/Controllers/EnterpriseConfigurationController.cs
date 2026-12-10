using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using System.ComponentModel.DataAnnotations;
using SATAxis.Domain.Entities;
using SATAxis.Application.Notifications;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/configuration")]
[ResourcePermission(ConfigurationPermissions.Read)]
public sealed class EnterpriseConfigurationController : ControllerBase
{
    private readonly IEnterpriseConfigurationService _configuration;
    private readonly IDemoDataService _demo;
    private readonly SATAxis.Api.Services.GovernedOperationsRealtimeNotifier? _realtime;
    private readonly IDevelopmentDatabaseResetService? _databaseReset;
    private readonly IHostEnvironment? _environment;
    private readonly IConfiguration? _hostConfiguration;
    private readonly IResourcePermissionEvaluator? _permissions;

    public EnterpriseConfigurationController(
        IEnterpriseConfigurationService configuration,
        IDemoDataService demo,
        SATAxis.Api.Services.GovernedOperationsRealtimeNotifier? realtime = null,
        IDevelopmentDatabaseResetService? databaseReset = null,
        IHostEnvironment? environment = null,
        IConfiguration? hostConfiguration = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _configuration = configuration;
        _demo = demo;
        _realtime = realtime;
        _databaseReset = databaseReset;
        _environment = environment;
        _hostConfiguration = hostConfiguration;
        _permissions = permissions;
    }

    private bool IsDevelopmentDatabaseResetEnabled()
    {
        if (_databaseReset is null)
        {
            return false;
        }

        if (_environment?.IsDevelopment() == true)
        {
            return true;
        }

#if DEBUG
        return true;
#else
        return _hostConfiguration?.GetValue("SATAxis:Development:AllowDatabaseReset", false) == true;
#endif
    }

    private bool CanResetDatabaseInCurrentEnvironment() =>
        IsDevelopmentDatabaseResetEnabled();

    private async Task<EnterpriseConfigurationSnapshotDto> ForCurrentUserAsync(EnterpriseConfigurationSnapshotDto snapshot, CancellationToken ct)
    {
        var keys = _permissions is null ? null : await _permissions.ReadCurrentAsync(ct);
        var canReadWorker = keys is null || keys.Contains(WorkerPermissions.Read, StringComparer.Ordinal)
            && keys.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal);
        return snapshot with
        {
            Demo = snapshot.Demo with { CanResetDatabase = CanResetDatabaseInCurrentEnvironment()
                && (keys is null || keys.Contains(ConfigurationPermissions.ResetDatabase, StringComparer.Ordinal)) },
            Worker = canReadWorker ? snapshot.Worker : null
        };
    }

    [HttpGet]
    public async Task<ActionResult<EnterpriseConfigurationSnapshotDto>> Get(
        CancellationToken cancellationToken
    )
    {
        return Ok(await ForCurrentUserAsync(await _configuration.GetSnapshotAsync(cancellationToken), cancellationToken));
    }

    [HttpPost("settings/update")]
    [ResourcePermission(ConfigurationPermissions.UpdateGeneral, ConfigurationPermissions.ManageDirectory, ConfigurationPermissions.ManageMail, ConfigurationPermissions.ManageGovernance)]
    public async Task<ActionResult<EnterpriseConfigurationSnapshotDto>> Update(
        [FromBody] UpdateEnterpriseConfigurationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var result = await ForCurrentUserAsync(await _configuration.UpdateAsync(request, cancellationToken), cancellationToken);
            if (_realtime is not null && request.Values.ContainsKey(SATAxis.Application.Operations.AccountRecipientRetentionPolicy.ParameterKey))
                await _realtime.PublishListCompositionAsync("AccountRecipientRetentionPolicy", cancellationToken: cancellationToken);
            return Ok(result);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (InvalidOperationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("externaldirectory/test")]
    [ResourcePermission(ConfigurationPermissions.ManageDirectory)]
    public async Task<ActionResult<ExternalDirectoryTestResultDto>> TestExternalDirectory(
        [FromBody] ExternalDirectoryTestRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _configuration.TestExternalDirectoryAsync(request, cancellationToken));
    }

    [HttpGet("externaldirectory/connections")]
    [ResourcePermission(ConfigurationPermissions.ManageDirectory)]
    public async Task<ActionResult<IReadOnlyList<ExternalDirectoryConnectionOptionDto>>> ExternalDirectoryConnections(CancellationToken cancellationToken)
        => Ok(await _configuration.GetExternalDirectoryConnectionsAsync(cancellationToken));

    [HttpPost("mail/test")]
    [ResourcePermission(ConfigurationPermissions.ManageMail)]
    public async Task<ActionResult<ConfigurationActionResultDto>> TestMail(
        [FromBody] MailTestRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _configuration.TestMailAsync(request, cancellationToken));
    }

    [HttpPost("mail/preview")]
    [ResourcePermission(ConfigurationPermissions.ManageMail)]
    public ActionResult<EmailTemplatePreviewResult> PreviewMail([FromBody] EmailTemplatePreviewRequest request)
    {
        try { return Ok(_configuration.PreviewMail(request)); }
        catch (InvalidOperationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("demo/load")]
    [ResourcePermission(ConfigurationPermissions.ManageTestData)]
    public async Task<ActionResult<DemoDataStatusDto>> LoadDemo(
        [FromBody] DemoDataActionRequest? request,
        CancellationToken cancellationToken
    )
    {
        return await RequestDemoOperationAsync(() => _demo.RequestLoadAsync(null, cancellationToken, request?.SetIdentifier));
    }

    [HttpPost("demo/activate")]
    [ResourcePermission(ConfigurationPermissions.ManageTestData)]
    public async Task<ActionResult<DemoDataStatusDto>> ActivateDemo(
        [FromBody] DemoDataActionRequest? request,
        CancellationToken cancellationToken
    )
    {
        return await RequestDemoOperationAsync(() => _demo.RequestActivateAsync(null, cancellationToken, request?.SetIdentifier));
    }

    [HttpPost("demo/deactivate")]
    [ResourcePermission(ConfigurationPermissions.ManageTestData)]
    public async Task<ActionResult<DemoDataStatusDto>> DeactivateDemo(
        [FromBody] DemoDataActionRequest? request,
        CancellationToken cancellationToken
    )
    {
        return await RequestDemoOperationAsync(() => _demo.RequestDeactivateAsync(null, cancellationToken, request?.SetIdentifier));
    }

    [HttpPost("demo/remove")]
    [ResourcePermission(ConfigurationPermissions.ManageTestData)]
    public async Task<ActionResult<DemoDataStatusDto>> RemoveDemo(
        [FromBody] DemoDataActionRequest? request,
        CancellationToken cancellationToken
    )
    {
        return await RequestDemoOperationAsync(() => _demo.RequestRemoveAsync(null, cancellationToken, request?.SetIdentifier));
    }

    [HttpGet("demo/sets")]
    public ActionResult<IReadOnlyList<SATAxis.Application.TestData.TestDataSetDefinition>> GetDemoSets()
        => Ok(_demo.GetSets());

    [HttpPost("demo/reset-database")]
    [ResourcePermission(ConfigurationPermissions.ResetDatabase)]
    public async Task<ActionResult<DevelopmentDatabaseResetResultDto>> ResetDevelopmentDatabase(
        CancellationToken cancellationToken
    )
    {
        if (!IsDevelopmentDatabaseResetEnabled() || _databaseReset is null)
        {
            return NotFound();
        }

        var currentUserPublicId = Guid.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var parsedUserId)
            ? parsedUserId
            : (Guid?)null;

        try
        {
            var result = await _databaseReset.ResetDatabaseAsync(currentUserPublicId, cancellationToken);
            return Ok(result with
            {
                Demo = result.Demo with { CanResetDatabase = true },
            });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    private async Task<ActionResult<DemoDataStatusDto>> RequestDemoOperationAsync(
        Func<Task<DemoDataStatusDto>> operation)
    {
        try
        {
            return Accepted(await operation());
        }
        catch (ExecutionQueueDisabledException ex)
        {
            return Conflict(new
            {
                message = ex.Message,
                queueName = ex.QueueName,
                action = "Abra Configuración → Worker y colas, active Importaciones y vuelva a ejecutar la operación."
            });
        }
        catch (ValidationException ex) { return BadRequest(new { message = ex.Message }); }
        catch (TestDataSetConflictException ex) { return Conflict(new { message = ex.Message }); }
    }
}

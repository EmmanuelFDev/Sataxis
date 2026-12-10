using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(PersonPermissions.Read)]
[Route("api/personaccessexclusions")]
public sealed class PersonAccessExclusionsController(IPersonAccessExclusionService service) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List([FromQuery] Guid personId, [FromQuery] AccessExclusionFilter filter, CancellationToken ct) =>
        Execute(async () => Ok(await service.PageAsync(personId, filter, ct)));

    [HttpGet("history")]
    public Task<IActionResult> History([FromQuery] Guid personId, [FromQuery] Guid? assignmentId,
        [FromQuery] Guid? ruleId, CancellationToken ct) =>
        Execute(async () => Ok(await service.HistoryAsync(personId, assignmentId, ruleId, ct)));

    [HttpGet("{id}")]
    public Task<IActionResult> Detail(Guid id, [FromQuery] Guid personId, CancellationToken ct) =>
        Execute(async () => (await service.ListAsync(personId, ct)).SingleOrDefault(row => row.Id == id) is { } row
            ? Ok(row) : NotFound(new { message = "La exclusión no está disponible para esta Identidad." }));

    [HttpPost("preview")]
    [ResourcePermission(PersonPermissions.ManageAccessExclusions)]
    public Task<IActionResult> Preview([FromBody] PersonAccessExclusionRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await service.PreviewAsync(request, ct)));

    [HttpPost]
    [ResourcePermission(PersonPermissions.ManageAccessExclusions)]
    public Task<IActionResult> Save([FromBody] PersonAccessExclusionRequest request, CancellationToken ct) =>
        Execute(async () => Ok(new { saved = true, executionQueueItemId = await service.SaveAsync(request, ct) }));

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> operation)
    {
        try { return await operation(); }
        catch (ResourceVersionConflictException) { return Conflict(new { message = "El contexto cambió. Actualice la vista previa antes de guardar." }); }
        catch (KeyNotFoundException) { return NotFound(new { message = "No se encontró la Identidad o la asignación." }); }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
        catch (ValidationException error) { return BadRequest(new { message = error.Message }); }
    }
}

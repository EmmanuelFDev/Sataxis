using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SATAxis.Api.Controllers;

[Route("api/companies")]
[ResourcePermission(CompanyPermissions.Read)]
public sealed class CompaniesController : DynamicCrudController<Company, CompanyDynamicQueryDto>
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly FluentValidation.IValidator<Company>? _validator;
    private readonly ICompanyModelService _model;
    // Decisión funcional: el circuito está desarrollado, pero el alta pública
    // permanece inhabilitada hasta habilitar expresamente esta capacidad.
    private static readonly bool CompanyCreationEnabled = false;

    public CompaniesController(
        ICrudService<Company> crud,
        IDynamicEntityQueryService<Company> dynamicQueries,
        ICompanyModelService model,
        IOptions<JsonOptions>? jsonOptions = null,
        FluentValidation.IValidator<Company>? validator = null
    ) : base(crud, dynamicQueries)
    {
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _validator = validator;
        _model = model;
    }

    [NonAction]
    public override Task<ActionResult<Company>> Create(Company entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("El alta requiere el contrato específico de Empresa.");

    [HttpPost]
    public async Task<ActionResult<CompanyModelSaveResponse>> CreateCompany(
        [FromBody] CreateCompanyRequest request, CancellationToken cancellationToken)
    {
        if (!CompanyCreationEnabled)
            return StatusCode(StatusCodes.Status501NotImplemented,
                new { code = "COMPANY_CREATION_NOT_IMPLEMENTED", error = "El alta de Empresas todavía no está implementada para uso público." });
        var response = await _model.CreateAsync(request, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<Company>> Get(Guid id, CancellationToken cancellationToken)
    {
        var company = await _model.GetForManagementAsync(id, cancellationToken);
        return company is null ? NotFound() : Ok(company);
    }

    [NonAction]
    public override Task<ActionResult<Company>> Update(Guid id, Company entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición de Empresa requiere su contrato PUT específico.");

    [NonAction]
    public override Task<ActionResult<Company>> UpdateViaPost(Guid id, Company entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición de Empresa requiere su contrato PUT específico.");

    [HttpPut("{id}")]
    [ResourcePermission(CompanyPermissions.UpdateAttributes)]
    public Task<ActionResult<CompanyModelSaveResponse>> Replace(Guid id, [FromBody] PutCompanyRequest request, CancellationToken cancellationToken)
        => SaveAsync(id, request, cancellationToken);

    [HttpPost("{id}/update")]
    [ResourcePermission(CompanyPermissions.UpdateAttributes)]
    public Task<ActionResult<CompanyModelSaveResponse>> ReplaceViaPost(Guid id, [FromBody] PutCompanyRequest request, CancellationToken cancellationToken)
        => SaveAsync(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(CompanyPermissions.UpdateAttributes)]
    public async Task<ActionResult<CompanyModelSaveResponse>> Patch(Guid id, [FromBody] PatchRequest<PutCompanyRequest> request, CancellationToken cancellationToken)
    {
        var current = await _model.GetForManagementAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { conflictCause = "StaleVersion", error = "La Empresa cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            var result = PartialUpdateContract<PutCompanyRequest>.Apply(ToPut(current), request, _jsonOptions);
            return await SaveAsync(id, result, cancellationToken);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Los valores del cambio no coinciden con el contrato de Empresa." });
        }
        catch (ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    private async Task<ActionResult<CompanyModelSaveResponse>> SaveAsync(Guid id, PutCompanyRequest request, CancellationToken cancellationToken)
    {
        var current = await _model.GetForManagementAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (request.RowVersion is not { Length: 8 })
            return BadRequest(new { error = "Debe indicar la versión leída de la Empresa." });
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { conflictCause = "StaleVersion", error = "La Empresa cambió desde su lectura. Recargue los datos antes de guardar." });

        var entity = new Company
        {
            Code = request.Code, Name = request.Name, LegalName = request.LegalName,
            TaxId = request.TaxId, Description = request.Description, RowVersion = request.RowVersion
        };
        if (_validator is not null)
        {
            var validation = await _validator.ValidateAsync(entity, cancellationToken);
            if (!validation.IsValid)
                return BadRequest(new { error = "La Empresa contiene valores no válidos.", errors = validation.Errors.Select(error => new { field = error.PropertyName, message = error.ErrorMessage }) });
        }
        try
        {
            var response = await _model.SaveAsync(id, request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException exception)
        {
            return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception));
        }
    }

    private static PutCompanyRequest ToPut(Company entity) => new()
    {
        Code = entity.Code, Name = entity.Name, LegalName = entity.LegalName,
        TaxId = entity.TaxId, Description = entity.Description, RowVersion = entity.RowVersion
    };

    [NonAction]
    public override Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return AdministrativeDeletionNotAvailableAsync();
    }

    [NonAction]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return AdministrativeDeletionNotAvailableAsync();
    }

    private Task<IActionResult> AdministrativeDeletionNotAvailableAsync()
    {
        return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status405MethodNotAllowed, new
               {
                   message = "La eliminación administrativa de Empresas no está disponible. El cierre del tenant será una operación específica cuando se implemente."
               }));
    }
}

using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonIntegralCreationService : IPersonIntegralCreationService
{
    private readonly SataxisDbContext _db;
    private readonly ICrudService<Person> _people;
    private readonly IPersonPublicBoundaryService _personBoundary;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IPersonOrganizationalAssignmentLifecycleService _organizationalAssignments;
    private readonly IAccessImpactService _accessImpact;
    private readonly IAgileEnterpriseService _agile;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAuditWriter _audit;
    private readonly ICurrentSysUserService? _currentSysUser;
    private readonly IResourcePermissionEvaluator? _permissions;

    public PersonIntegralCreationService(
        SataxisDbContext db,
        ICrudService<Person> people,
        IPersonPublicBoundaryService personBoundary,
        IFormalOrganizationLifecycleService lifecycle,
        IPersonOrganizationalAssignmentLifecycleService organizationalAssignments,
        IAccessImpactService accessImpact,
        IAgileEnterpriseService agile,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit,
        ICurrentSysUserService? currentSysUser = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _people = people;
        _personBoundary = personBoundary;
        _lifecycle = lifecycle;
        _organizationalAssignments = organizationalAssignments;
        _accessImpact = accessImpact;
        _agile = agile;
        _tasks = tasks;
        _audit = audit;
        _currentSysUser = currentSysUser;
        _permissions = permissions;
    }

    public async Task<UseCaseResponse> CreateAsync(
        CreateIntegralPersonRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.Person is null)
        {
            return UseCaseResponse.BadRequest("La Identidad es obligatoria para realizar el alta integral.");
        }

        try
        {
            return await SataxisEfTransaction.ExecuteAsync(
                _db,
                async ct =>
                {
                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                    var requiredPermissions = await RequireCreationPermissionsAsync(request, ct);
                    var reservation = await _db.Persons.IgnoreQueryFilters()
                        .SingleOrDefaultAsync(x => x.EmployeeNumber == request.Person.EmployeeNumber, ct);
                    if (reservation is not null)
                    {
                        if (!reservation.CreationPending || reservation.IsDeleted) return DuplicateEmployeeNumberResponse();
                        await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, reservation.Id, ct);
                        var discarded = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                            .AnyAsync(x => x.EntityType == nameof(Person) && x.EntityId == reservation.Id
                                && x.OperationType == ExecutionOperationTypes.Create
                                && (x.Status == ExecutionQueueStatuses.Cancelled || x.Status == ExecutionQueueStatuses.Rejected), ct);
                        if (!discarded) return DuplicateEmployeeNumberResponse();
                    }
                    var resolution = await _personBoundary.ResolveWriteAsync(request.Person, ct);
                    if (resolution.Error is not null)
                    {
                        throw new IntegralPersonCreationRejectedException(resolution.Error);
                    }
                    var personInput = resolution.Person!;

                    var costCenterValidation = await _lifecycle.ValidatePersonCostCenterAsync(
                        personInput.CompanyId,
                        personInput.CostCenterId,
                        ct);
                    if (costCenterValidation is not null)
                    {
                        throw new IntegralPersonCreationRejectedException(costCenterValidation);
                    }

                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                    var accountDecisions = request.LogicalAccountDecisions is { } submitted
                        ? await LogicalAccountDecisionValidation.AcceptAsync(_db, _currentSysUser?.SysUserPublicId, submitted,
                            await ReadLogicalAccountRequirementsAsync(personInput, request, ct), ct)
                        : null;
                    request = NormalizeDefinition(request with { LogicalAccountDecisions = null });
                    var scopes = CreationScopes(request);
                    var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
                    string? reason;
                    try { reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonRequirements.EffectiveMode); }
                    catch (ValidationException error) { throw new IntegralPersonCreationRejectedException(UseCaseResponse.BadRequest(error.Message)); }
                    var governed = false;
                    foreach (var scope in scopes)
                        governed |= (await ActionGovernancePolicyResolver.ResolveAsync(_db, scope.EntityType, scope.OperationType, ct)).ExecutionMode != ActionExecutionModes.Immediate;
                    if (!governed)
                        await ModelChangeAdmissionGuard.RequireProposalAsync(_db, new(nameof(Person), reservation?.Id ?? 0, "",
                            ExecutionOperationTypes.Create, "Crear Identidad y sus asignaciones", reason, "{}",
                            JsonSerializer.Serialize(request, PersonDefinitionModelCommand.Json), [],
                            OperationVariant: PersonDefinitionModelCommand.Creation,
                            ModelDefinitionJson: await PersonDefinitionDependencies.CreationAsync(_db, request, ct, accountDecisions)), ct);
                    personInput.CreationPending = governed;
                    if (governed) personInput.EmploymentStatus = "Inactive";
                    Person person;
                    if (reservation is null) person = await _people.CreateAsync(personInput, ct);
                    else
                    {
                        CopyReservation(personInput, reservation);
                        await _db.SaveChangesAsync(ct); person = reservation;
                    }
                    if (governed)
                    {
                        await PersonDefinitionPreview.RunAsync(_db, person.Id, async () =>
                        {
                            person.CreationPending = false;
                            person.EmploymentStatus = request.Person.EmploymentStatus;
                            await _db.SaveChangesAsync(ct);
                            await ApplyAssignmentsAsync(person, request, reason, ct);
                            return true;
                        }, ct);
                        person = await _db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id, ct);
                        var definition = request with { OperationReason = null, Person = request.Person with { OperationReason = null } };
                        var task = await PersonDefinitionModelCommand.PrepareAsync(_db, _tasks, person, person.Id,
                            PersonDefinitionModelCommand.Creation, definition, "{}",
                            await PersonDefinitionDependencies.CreationAsync(_db, request, ct, accountDecisions), scopes,
                            $"Crear Identidad {person.FullName} y sus asignaciones iniciales", ct, reason: reason,
                            requiredPermissions: requiredPermissions);
                        await _audit.WriteCapturedChangeAsync("RequestPersonCreation", nameof(Person), person.PublicId,
                            before: null, after: definition, context: new { TaskId = task.Id }, justification: reason ?? string.Empty,
                            required: reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                            message: "Se registró el alta completa de Identidad; ninguna asignación estará vigente antes de su aplicación conjunta.");
                        return UseCaseResponse.Created(new GovernedUpdateReceipt(false, "person", person.PublicId, task.Id, task));
                    }
                    using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true, integralAccountDecisions: accountDecisions);
                    await ApplyAssignmentsAsync(person, request, reason, ct);
                    await _audit.WriteCapturedChangeAsync("CreatePerson", nameof(Person), person.PublicId,
                        before: null, after: request with { OperationReason = null, Person = request.Person with { OperationReason = null } },
                        context: new { },
                        justification: reason ?? string.Empty, required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                        cancellationToken: ct, message: "Se creó la Identidad con sus asignaciones iniciales.");
                    var noticeTasks = authority.ContinuationTaskIds.Distinct().ToArray();
                    await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.Create],
                        noticeTasks.Length > 0 ? [person.Id] : [], ct, noticeTasks.Length > 0 ? noticeTasks[0] : null,
                        scopeTaskIds: noticeTasks.Length > 0 ? noticeTasks : null);
                    return UseCaseResponse.Created(await _personBoundary.ToResponseAsync(person, ct));
                },
                cancellationToken, IsolationLevel.Serializable);
        }
        catch (IntegralPersonCreationRejectedException exception)
        {
            return exception.Response;
        }
        catch (SATAxis.Application.Common.ResourceVersionConflictException exception)
        {
            return UseCaseResponse.Conflict(exception.Message);
        }
        catch (ValidationException exception)
        {
            return UseCaseResponse.BadRequest(exception.Message);
        }
        catch (DbUpdateException exception) when (IsDuplicateEmployeeNumber(exception))
        {
            return DuplicateEmployeeNumberResponse();
        }
    }

    private async Task ApplyAssignmentsAsync(Person person, CreateIntegralPersonRequest request, string? operationReason, CancellationToken ct)
    {
        foreach (var assignment in request.OrganizationalAssignments ?? [])
        {
            var response = await _organizationalAssignments.CreateAsync(
                new CreatePersonOrganizationalAssignmentRequest(
                    person.PublicId,
                    assignment.OrganizationUnitPositionId,
                    assignment.IsPrimary,
                    assignment.ValidFrom,
                    assignment.ValidTo,
                    operationReason, Exclusions: assignment.Exclusions),
                ct);
            EnsureSuccessful(response);
        }

        foreach (var laborRoleId in request.LaborRoleIds ?? [])
        {
            var result = await _accessImpact.AssignLaborRoleAsync(
                person.PublicId,
                laborRoleId,
                new AccessImpactRequest(
                    Execute: true,
                    DryRun: false,
                    Reason: operationReason ?? string.Empty),
                ct);
            if (result is null || !result.Success)
            {
                throw new IntegralPersonCreationRejectedException(
                    UseCaseResponse.NotFound("No se encontró la Identidad o el Rol Laboral solicitado."));
            }
        }

        foreach (var assignment in request.AgileRoleAssignments ?? [])
        {
            if (assignment.StructureId == Guid.Empty || assignment.AgileRoleId == Guid.Empty)
            {
                throw new IntegralPersonCreationRejectedException(
                    UseCaseResponse.NotFound("No se encontró la estructura o el Rol Agile solicitado."));
            }
            await _agile.CreatePersonAgileRoleAssignmentAsync(
                new SavePersonAgileRoleAssignmentRequest(
                    person.PublicId,
                    assignment.StructureType,
                    assignment.StructureId,
                    assignment.AgileRoleId,
                    assignment.AssignmentMode,
                    assignment.ValidFrom,
                    assignment.ValidTo,
                    operationReason ?? assignment.Reason, Exclusions: assignment.Exclusions),
                ct);
        }
        if (_db.PersonDefinitionExecution is { IntegralAccountGroupId: Guid group, IntegralAccountDecisions: { } decisions })
            await PersonIntegralAccountRoutes.EnqueuePreparationsAsync(_db, group, person.Id, decisions, ct);
    }

    private static UseCaseResponse DuplicateEmployeeNumberResponse() =>
        new(UseCaseHttpStatus.Conflict, new
        {
            message = "Ya existe una Identidad con el legajo indicado.",
            field = "employeeNumber"
        });

    private static bool IsDuplicateEmployeeNumber(DbUpdateException exception) =>
        exception.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().Any(error =>
            (error.Number is 2601 or 2627) &&
            error.Message.Contains("IX_Person_EmployeeNumber", StringComparison.Ordinal));

    private static void EnsureSuccessful(
        UseCaseResponse response
    )
    {
        var status = (int)response.Status;
        if (status is < 200 or >= 300)
        {
            throw new IntegralPersonCreationRejectedException(response);
        }
    }

    private sealed class IntegralPersonCreationRejectedException : Exception
    {
        public IntegralPersonCreationRejectedException(
            UseCaseResponse response
        )
            : base("El alta integral de Identidad fue rechazada y se revirtió por completo.")
        {
            Response = response;
        }

        public UseCaseResponse Response { get; }
    }
}

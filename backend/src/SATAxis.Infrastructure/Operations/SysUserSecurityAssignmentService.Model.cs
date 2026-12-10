using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysUserSecurityAssignmentService
{
    private static readonly string[] UserModelOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.UpdateSystemAssignments];
    private SataxisDbContext ModelDb => (_data as EfApplicationDataSession)?.Context
        ?? throw new InvalidOperationException("El gobierno de Usuarios requiere la sesión de persistencia del sistema.");

    private Task<OperationResult<SysUserResponse>> SubmitUserModelAsync(Guid? id, SaveSysUserRequest input,
        PutSysUserRequest? request, bool updateAuthentication, CancellationToken ct)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalUserAsync(id, input, request, updateAuthentication, key, ct)
            : SaveUserModelAsync(id, input, request, updateAuthentication, ct);

    internal async Task<OperationResult<SysUserResponse>> SaveLocalUserAsync(Guid? id, SaveSysUserRequest input,
        PutSysUserRequest? request, bool updateAuthentication, Guid key, CancellationToken ct)
    {
        var result = await SaveUserModelAsync(id, input, request, updateAuthentication, ct, key);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task) return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(ModelDb, _tasks!, task, ApplyLocalDefinitionAsync, ct);
        var current = await GetSysUserAsync(result.Value.Id, ct)
            ?? throw new InvalidOperationException("No se encontró el Usuario registrado.");
        return OperationResult<SysUserResponse>.Success(current with { GovernedTask = applied });
    }

    private Task<OperationResult<SysUserResponse>> SaveUserModelAsync(Guid? id, SaveSysUserRequest input,
        PutSysUserRequest? request, bool updateAuthentication, CancellationToken ct, Guid? submissionKey = null)
        => GovernedCatalogCommand.ExecuteAsync(ModelDb, async token =>
        {
            var user = id.HasValue ? await ModelDb.SysUsers.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && user is null) return OperationResult<SysUserResponse>.NotFound();
            if (user is not null)
            {
                await ModelDb.Entry(user).ReloadAsync(token); ConsoleUpdateExecution.Validate(request!, user.RowVersion);
                if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysUser), user.Id, token))
                    return OperationResult<SysUserResponse>.Conflict("El Usuario tiene un cambio pendiente; espere su resolución.");
            }
            var before = user is null ? null : await ReadUserModelAsync(user, token);
            if (user is not null && (!request!.SysGroupCollectionVersion.SequenceEqual(before!.SysGroupCollectionVersion)
                || !request.SysRoleCollectionVersion.SequenceEqual(before.SysRoleCollectionVersion)))
                return OperationResult<SysUserResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");
            if (user is not null && !updateAuthentication) input = input with { UserType = user.UserType };
            if ((user is null || updateAuthentication) && ValidatePassword(input, user) is { } passwordError)
                throw new ValidationException(passwordError);
            var person = await ResolvePersonIdAsync(input.PersonId, token);
            if (!person.Found) throw new ValidationException("La Identidad seleccionada no existe o ya no está disponible.");
            if (person.Id.HasValue) input = input with { Email = person.Email, DisplayName = person.DisplayName };
            if (await ValidateSysUserAsync(input, user?.Id, token) is { } error) throw new ValidationException(error);
            var originalId = user?.Id ?? 0;
            if (person.Id.HasValue && await ModelDb.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.PersonId == person.Id && x.Id != originalId, token))
                throw new ValidationException("La Identidad seleccionada ya está vinculada a otro Usuario del Sistema.");
            var normalized = new SysUser(); ApplySysUser(normalized, input, person.Id);
            var after = UserPut(normalized, input.PersonId, input.SysGroupIds, input.SysRoleIds,
                user?.RowVersion ?? [], before?.SysGroupCollectionVersion ?? [], before?.SysRoleCollectionVersion ?? []);
            await ValidateUserModelAsync(user, after, token);
            var creation = user is null || user.CreationPending;
            var requested = request?.RequestedProperties;
            if (requested?.Contains("personId", StringComparer.OrdinalIgnoreCase) == true)
                requested = requested.Concat(["email", "displayName"]).Distinct(StringComparer.Ordinal).ToArray();
            var intent = creation ? null : PartialUpdateContract<PutSysUserRequest>.Describe(before!, after, GovernedCatalogCommand.Json, requested);
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : UserOperations(before!, after, intent!);
            UserAuthenticationMaterial? authentication = null;
            if (user is not null && updateAuthentication)
            {
                var candidate = new SysUser { UserType = user.UserType, AuthenticationSource = user.AuthenticationSource,
                    PasswordHash = user.PasswordHash, PasswordMetadata = user.PasswordMetadata, AllowLocalPasswordFallback = user.AllowLocalPasswordFallback };
                ApplySysUser(candidate, input, person.Id); ApplyPassword(candidate, input);
                var proposed = Authentication(candidate, input.Password is not null);
                if (proposed != Authentication(user, false)) authentication = proposed;
            }
            var permissionOperations = operations.ToList();
            if (authentication is not null || creation && updateAuthentication)
                permissionOperations.Add("UpdateAuthentication");
            if (creation)
            {
                if (after.IsActive) permissionOperations.Add(ExecutionOperationTypes.Activate);
                if (after.SysGroupIds.Count > 0 || after.SysRoleIds.Count > 0)
                    permissionOperations.Add(ExecutionOperationTypes.UpdateSystemAssignments);
            }
            var requiredPermissions = await SecurityDefinitionPermissions.RequireAsync(_permissions, nameof(SysUser), permissionOperations, token);
            if (operations.Count == 0 && authentication is null)
            {
                if (user!.PersonId is long personId && !user.IsActive && requested?.Contains("isActive", StringComparer.OrdinalIgnoreCase) == true)
                {
                    var identityId = await ModelDb.Persons.AsNoTracking().Where(x => x.Id == personId).Select(x => x.PublicId).SingleOrDefaultAsync(token);
                    if (identityId != Guid.Empty && await PersonLinkedUserLifecycle.ShouldRestoreAsync(ModelDb, user, identityId, token))
                        await _audit.WriteCapturedOperationReasonAsync(ExecutionOperationTypes.Deactivate, nameof(SysUser), user.PublicId,
                            newValues: new { user.IsActive, IdentityId = identityId }, justification: input.OperationReason ?? string.Empty,
                            cancellationToken: token, module: "Seguridad interna", category: "Autorización",
                            message: "El administrador decidió mantener inactivo el Usuario del Sistema.");
                }
                return OperationResult<SysUserResponse>.Success((await GetSysUserAsync(user!.PublicId, token))!);
            }
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(ModelDb, nameof(SysUser), user?.Id ?? 0, before, after, token, intent);
            if (user is null)
            {
                user = normalized; ApplyPassword(user, input); user.IsActive = false; user.CreationPending = true;
                ModelDb.SysUsers.Add(user); await ModelDb.SaveChangesAsync(token);
                var state = await ReadUserModelAsync(user, token);
                after = UserPut(normalized, input.PersonId, input.SysGroupIds, input.SysRoleIds, user.RowVersion,
                    state.SysGroupCollectionVersion, state.SysRoleCollectionVersion);
                // La reserva comparte la instancia normalizada, pero conserva el estado solicitado sólo en la propuesta.
                after = CopyUserPut(after, user.RowVersion, after.SysGroupIds, after.SysRoleIds, after.SysGroupCollectionVersion, after.SysRoleCollectionVersion, input.IsActive);
            }
            if (operations.Count > 0 && (submissionKey.HasValue || await GovernedCatalogCommand.NeedsGovernanceAsync(ModelDb, nameof(SysUser), operations, token)))
            {
                var protectedCredentials = authentication is null ? null : (ModelDb.ConfigurationSecrets
                    ?? throw new InvalidOperationException("No está disponible la protección de la propuesta de autenticación."))
                    .Protect(JsonSerializer.Serialize(authentication, GovernedCatalogCommand.Json));
                var task = await GovernedCatalogCommand.PrepareAsync(ModelDb,
                    _tasks ?? throw new InvalidOperationException("No está disponible el gobierno de Usuarios."), _audit, user,
                    creation ? null : SysUserDefinition.From(before!), SysUserDefinition.From(after), intent, operations, await UserDependenciesAsync(user.Id, after, protectedCredentials, token),
                    authentication is null ? "Guardar Usuario del Sistema" : "Guardar Usuario y autenticación administrativa conjuntamente", input.OperationReason, token, submissionKey, requiredPermissions);
                if (protectedCredentials is not null && submissionKey.HasValue)
                {
                    var proposal = await ModelDb.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync(x => x.PublicId == task.Id, token);
                    var state = JsonNode.Parse(proposal.Snapshot.ApplicationCheckpointJson!)!.AsObject();
                    state["protectedCredentials"] = protectedCredentials;
                    proposal.Snapshot.ApplicationCheckpointJson = state.ToJsonString();
                    await ModelDb.SaveChangesAsync(token);
                }
                else if (protectedCredentials is not null)
                {
                    var internalTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(ModelDb).Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(token);
                    var snapshot = await ModelDb.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == internalTaskId && !x.IsDeleted, token);
                    var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!.AsObject(); state["protectedCredentials"] = protectedCredentials;
                    snapshot.ApplicationCheckpointJson = state.ToJsonString(); await ModelDb.SaveChangesAsync(token);
                }
                return OperationResult<SysUserResponse>.Success((await GetSysUserAsync(user.PublicId, token))! with { GovernedTask = task });
            }
            var auditReason = await SecurityOperationAudit.CaptureAsync(ModelDb, nameof(SysUser),
                operations.Count > 0 ? operations : [ExecutionOperationTypes.UpdateAttributes], input.OperationReason, token);
            await PersistUserModelAsync(user, after, authentication, creation, auditReason, token);
            await CatalogModelNotice.PublishAppliedAsync(ModelDb, user,
                operations.Count > 0 ? operations : [ExecutionOperationTypes.UpdateAttributes], token,
                beforeValues: before, afterValues: after);
            return OperationResult<SysUserResponse>.Success((await GetSysUserAsync(user.PublicId, token))!);
        }, ct);

    public Task ApplyModelByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(ModelDb, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(ModelDb, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(ModelDb, taskId, nameof(SysUser), UserModelOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyUserDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, snapshot, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyUserDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, null, ct);

    private async Task<string> ApplyUserDefinitionAsync(ModelDefinitionApplication change, string command,
        AccessChangeEntitySnapshot? snapshot, GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(SysUser)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !UserModelOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a una definición de Usuario.");
        var user = await ModelDb.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, ct);
        await ModelDb.Entry(user).ReloadAsync(ct);
        if (change.Request is not null && payload.RootElement.TryGetProperty("userContext", out var context))
        {
            if (context.GetString() != UserReferenceVersion.Capture(user, true))
                throw new ResourceVersionConflictException("Cambió la identidad o la seguridad del Usuario.");
        }
        else change.RequireVersion(user.RowVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutSysUserRequest>(change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement,
            "sysGroupCollectionVersion", "sysRoleCollectionVersion");
        var after = GovernedModelDefinitionJson.Read<SysUserDefinition>(change.AfterJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json).ToRequest(Convert.FromBase64String(change.Version));
        var before = await ReadUserModelAsync(user, ct, after.SysGroupCollectionVersion, after.SysRoleCollectionVersion);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!user.CreationPending || user.IsActive || before.SysGroupIds.Count != 0 || before.SysRoleIds.Count != 0)
                throw new InvalidOperationException("El Usuario ya no conserva su reserva inactiva sin privilegios.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            change.RequireBaseVersion(version);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(SysUserDefinition.From(before), GovernedCatalogCommand.Json), change.BeforeJson);
            change.RequireOperations(payload.RootElement, UserOperations(before, after, intent!));
        }
        var protectedCredentials = snapshot is null
            ? JsonNode.Parse(change.Request!.Snapshot.ApplicationCheckpointJson!)!["protectedCredentials"]?.GetValue<string>()
            : TechnicalConfigurationModelCommand.ReadProtectedCredentials(snapshot);
        GovernedModelUpdateIntent.RequireSameJson(await UserDependenciesAsync(user.Id, after, protectedCredentials, ct), payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        var authentication = protectedCredentials is null ? null : JsonSerializer.Deserialize<UserAuthenticationMaterial>(
            (ModelDb.ConfigurationSecrets ?? throw new InvalidOperationException("No está disponible la protección de autenticación.")).Unprotect(protectedCredentials), GovernedCatalogCommand.Json);
        await ValidateUserModelAsync(user, after, ct);
        await PersistUserModelAsync(user, after, authentication, user.CreationPending,
            OperationAuditReason.Reused(change.OperationReason), ct);
        if (snapshot is not null && checkpoint is not null)
        {
            var privateState = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!.AsObject();
            privateState.Remove("protectedCredentials");
            snapshot.ApplicationCheckpointJson = privateState.ToJsonString();
            await checkpoint.CompleteAsync(ModelDb, [], ct);
        }
        await CatalogModelNotice.PublishAppliedAsync(ModelDb, user,
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : UserOperations(before, after, intent!), ct,
            change.JobId, beforeValues: change.Request is null ? null : before, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            SysUserDefinition.From(await ReadUserModelAsync(user, ct)), GovernedCatalogCommand.Json);
    }

    private async Task PersistUserModelAsync(SysUser user, PutSysUserRequest after, UserAuthenticationMaterial? authentication,
        bool creation, OperationAuditReason auditReason, CancellationToken ct)
    {
        var person = await ResolvePersonIdAsync(after.PersonId, ct);
        if (!person.Found || (person.Id.HasValue && (person.Email != after.Email || person.DisplayName != after.DisplayName)))
            throw new ValidationException("El perfil de la Identidad cambió. Revise la propuesta antes de continuar.");
        var input = after.ToSaveRequest(user.UserType);
        if (await ValidateSysUserAsync(input, user.Id, ct) is { } error) throw new ValidationException(error);
        var before = await ReadUserModelAsync(user, ct, after.SysGroupCollectionVersion, after.SysRoleCollectionVersion);
        var oldMode = new { user.UserType, user.AuthenticationSource };
        ApplySysUser(user, input, person.Id, updateAuthentication: false);
        if (authentication is not null)
        {
            user.UserType = authentication.UserType; user.AuthenticationSource = authentication.AuthenticationSource;
            user.PasswordHash = authentication.PasswordHash; user.PasswordMetadata = authentication.PasswordMetadata;
            user.AllowLocalPasswordFallback = authentication.AllowLocalPasswordFallback;
            if (authentication.ResetLockout) { user.FailedLoginAttempts = 0; user.LockedUntil = null; }
        }
        user.CreationPending = false; user.UpdatedAt = DateTimeOffset.UtcNow; await ModelDb.SaveChangesAsync(ct);
        var groupVersion = (await GetSysGroupsByInternalIdAsync(user.Id, ct)).Value!.CollectionVersion;
        var groups = await SyncSysGroupsImmediateAsync(user.PublicId, after.SysGroupIds, groupVersion, auditReason, ct, validateAdministrator: false);
        if (groups.Status != OperationStatus.Success) throw new ValidationException(groups.Error);
        var roleVersion = (await GetSysRolesByInternalIdAsync(user.Id, ct)).Value!.CollectionVersion;
        var roles = await SyncSysRolesImmediateAsync(user.PublicId, after.SysRoleIds, roleVersion, auditReason, ct, validateAdministrator: false);
        if (roles.Status != OperationStatus.Success) throw new ValidationException(roles.Error);
        var change = PartialUpdateContract<PutSysUserRequest>.Describe(before, after, GovernedCatalogCommand.Json);
        if (creation || authentication is not null || change.ChangedProperties.Any(x => x is not ("sysGroupIds" or "sysRoleIds" or "sysGroupCollectionVersion" or "sysRoleCollectionVersion")))
            await SecurityOperationAudit.WriteChangeAsync(_audit, creation ? "Create" : "Update", nameof(SysUser), user.PublicId,
                before: creation ? null : before, after,
                auditContext: new { UpdateIntent = creation ? null : change, BaseRowVersion = Convert.ToBase64String(after.RowVersion),
                    AuthenticationBefore = oldMode, AuthenticationAfter = new { user.UserType, user.AuthenticationSource } }, auditReason, ct);
        if (authentication?.ResetLockout == true)
            await SecurityOperationAudit.WriteAsync(_audit, "ResetPassword", nameof(SysUser), user.PublicId,
                null, null, auditReason, ct,
                message: "Se restableció la contraseña local y se retiró su bloqueo por intentos fallidos.");
    }

    private async Task<PutSysUserRequest> ReadUserModelAsync(SysUser user, CancellationToken ct, byte[]? groupVersion = null, byte[]? roleVersion = null)
    {
        var personId = user.PersonId.HasValue ? await ModelDb.Persons.IgnoreQueryFilters().Where(x => x.Id == user.PersonId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
        var groups = (await GetSysGroupsByInternalIdAsync(user.Id, ct)).Value!; var roles = (await GetSysRolesByInternalIdAsync(user.Id, ct)).Value!;
        return UserPut(user, personId, groups.Items.Where(x => x.Assigned && x.CanManage).Select(x => x.Id).ToArray(),
            roles.Items.Where(x => x.Assigned).Select(x => x.Id).ToArray(), user.RowVersion, groupVersion ?? groups.CollectionVersion, roleVersion ?? roles.CollectionVersion);
    }
    private static PutSysUserRequest UserPut(SysUser user, Guid? personId, IReadOnlyCollection<Guid> groups, IReadOnlyCollection<Guid> roles, byte[] version, byte[] groupVersion, byte[] roleVersion)
        => new() { Username = user.Username, Email = user.Email, DisplayName = user.DisplayName, IsActive = user.IsActive, PersonId = personId,
            SysGroupIds = groups.Order().ToArray(), SysRoleIds = roles.Order().ToArray(), RowVersion = version.ToArray(), SysGroupCollectionVersion = groupVersion.ToArray(), SysRoleCollectionVersion = roleVersion.ToArray() };
    private static PutSysUserRequest CopyUserPut(PutSysUserRequest source, byte[] version, IReadOnlyCollection<Guid> groups, IReadOnlyCollection<Guid> roles, byte[] groupVersion, byte[] roleVersion, bool? active = null, string? operationReason = null)
        => new() { Username = source.Username, Email = source.Email, DisplayName = source.DisplayName, IsActive = active ?? source.IsActive, PersonId = source.PersonId,
            SysGroupIds = groups.Order().ToArray(), SysRoleIds = roles.Order().ToArray(), RowVersion = version.ToArray(), SysGroupCollectionVersion = groupVersion.ToArray(), SysRoleCollectionVersion = roleVersion.ToArray(),
            OperationReason = operationReason ?? source.OperationReason };
    private static IReadOnlyList<string> UserOperations(PutSysUserRequest before, PutSysUserRequest after, UpdateIntent intent)
    {
        var result = ModelChangeOperations.ForChanges(intent.ChangedProperties.Any(x => x is not ("isActive" or "sysGroupIds" or "sysRoleIds" or "sysGroupCollectionVersion" or "sysRoleCollectionVersion")),
            false, intent.ChangedProperties.Contains("isActive"), after.IsActive ? "Active" : "Inactive").ToList();
        if (!after.SysGroupIds.ToHashSet().SetEquals(before.SysGroupIds) || !after.SysRoleIds.ToHashSet().SetEquals(before.SysRoleIds))
            result.Add(ExecutionOperationTypes.UpdateSystemAssignments);
        return result;
    }
    private static UserAuthenticationMaterial Authentication(SysUser user, bool reset) => new(user.UserType, user.AuthenticationSource,
        user.PasswordHash, user.PasswordMetadata, user.AllowLocalPasswordFallback, reset);
    private sealed record UserAuthenticationMaterial(string UserType, string AuthenticationSource, string PasswordHash,
        string PasswordMetadata, bool AllowLocalPasswordFallback, bool ResetLockout)
    { public override string ToString() => nameof(UserAuthenticationMaterial); }
}

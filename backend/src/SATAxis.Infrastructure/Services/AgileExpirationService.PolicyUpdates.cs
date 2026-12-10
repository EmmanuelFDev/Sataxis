using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    public Task<UseCaseResponse> UpdatePolicyAsync(string sourceType, Guid? sourceId,
        PutAgileExpirationPolicyRequest request, CancellationToken cancellationToken = default)
        => UpdatePolicyCoreAsync(sourceType, sourceId, _ => request, false, cancellationToken);

    public Task<UseCaseResponse> PatchPolicyAsync(string sourceType, Guid? sourceId,
        JsonElement payload, CancellationToken cancellationToken = default)
        => UpdatePolicyCoreAsync(sourceType, sourceId, current =>
            PartialUpdateContract<PutAgileExpirationPolicyRequest>.Apply(current,
                PartialUpdateContract<PutAgileExpirationPolicyRequest>.Read(payload, ConsoleUpdateExecution.Json),
                ConsoleUpdateExecution.Json), true, cancellationToken);

    private Task<UseCaseResponse> UpdatePolicyCoreAsync(string sourceType, Guid? sourceId,
        Func<PutAgileExpirationPolicyRequest, PutAgileExpirationPolicyRequest> read, bool partial, CancellationToken token)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            var normalized = NormalizeSourceType(sourceType);
            if (normalized is null || sourceId == Guid.Empty)
                return UseCaseResponse.BadRequest("La fuente Agile no es válida.");
            var internalId = sourceId.HasValue
                ? await ResolveSourceInternalIdAsync(normalized, sourceId.Value, false, ct) : null;
            if (sourceId.HasValue && !internalId.HasValue)
                return UseCaseResponse.BadRequest("La entidad seleccionada no existe o ya no está disponible.");
            var sourceName = internalId.HasValue ? await ResolveSourceNameAsync(normalized, internalId.Value, ct) : null;
            if (internalId.HasValue && sourceName is null)
                return UseCaseResponse.BadRequest("La entidad seleccionada no existe o ya no está disponible.");

            var key = PolicyKey(normalized, internalId);
            var parameter = await _db.SystemParameters.SingleOrDefaultAsync(x => !x.IsDeleted && x.Key == key, ct);
            // Una excepción ausente no es una copia editable de la política heredada.
            if (partial && sourceId.HasValue && parameter is null)
                return UseCaseResponse.NotFound("No se encontró la excepción de vencimiento. Cree su configuración completa.");
            var policy = ParsePolicy(parameter?.Value);
            var before = new PutAgileExpirationPolicyRequest
            {
                RowVersion = parameter?.RowVersion ?? LogicalResourceVersion.Encode(0),
                Policy = policy.Policy, NoticeDays = policy.NoticeDays, GraceDays = policy.GraceDays
            };
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, before.RowVersion);
            var canonicalPolicy = AgileExpirationPolicies.All.FirstOrDefault(x => x.Equals(request.Policy, StringComparison.OrdinalIgnoreCase));
            if (canonicalPolicy is null) return UseCaseResponse.BadRequest("La política de vencimiento no es válida.");
            request.Policy = canonicalPolicy;
            var intent = PartialUpdateContract<PutAgileExpirationPolicyRequest>.Describe(before, request,
                ConsoleUpdateExecution.Json, request.RequestedProperties);
            var creatingOverride = sourceId.HasValue && parameter is null;
            if (!creatingOverride && intent.ChangedProperties.Count == 0)
                return UseCaseResponse.Ok(PolicyDto(normalized, sourceId, sourceName, policy, parameter));
            var audit = _audit ?? throw new InvalidOperationException("La política de vencimiento requiere auditoría transaccional.");
            var created = parameter is null;
            if (parameter is null)
            {
                parameter = new SystemParameter
                {
                    Key = key, ValueType = "Json", Group = ParameterGroup,
                    Description = sourceId.HasValue ? $"Excepción de vencimiento para {sourceName}."
                        : $"Política de vencimiento predeterminada para {GetSourceTypeLabel(normalized)}."
                };
                _db.SystemParameters.Add(parameter);
            }
            policy = new StoredPolicy(canonicalPolicy, request.NoticeDays, request.GraceDays);
            parameter.Value = JsonSerializer.Serialize(policy);
            parameter.IsSensitive = false;
            parameter.IsEditable = true;
            parameter.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await audit.WriteAsync(created ? "Create" : "Update", "AgileExpirationPolicy", sourceId,
                created ? null : before,
                new { SourceType = normalized, SourceId = sourceId, UpdateIntent = intent,
                    BaseRowVersion = Convert.ToBase64String(request.RowVersion), policy.Policy, policy.NoticeDays, policy.GraceDays },
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: "Se guardó la política de vencimiento Agile.");
            return UseCaseResponse.Ok(PolicyDto(normalized, sourceId, sourceName, policy, parameter));
        }, token);

    private static AgileExpirationPolicyDto PolicyDto(string sourceType, Guid? sourceId, string? sourceName,
        StoredPolicy policy, SystemParameter? parameter)
        => new(sourceType, sourceId, sourceName, policy.Policy, policy.NoticeDays, policy.GraceDays,
            sourceId.HasValue, parameter?.CreatedAt, parameter?.UpdatedAt)
        { RowVersion = parameter?.RowVersion ?? LogicalResourceVersion.Encode(0) };
}

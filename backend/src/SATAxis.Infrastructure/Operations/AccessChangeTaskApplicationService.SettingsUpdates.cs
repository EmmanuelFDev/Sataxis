using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    public Task<UseCaseResponse> UpdateActionGovernanceSettingsAsync(PutActionGovernanceSettingsRequest request, CancellationToken cancellationToken = default)
        => UpdateSettingsCoreAsync(_ => request, cancellationToken);

    public Task<UseCaseResponse> PatchActionGovernanceSettingsAsync(JsonElement payload, CancellationToken cancellationToken = default)
        => UpdateSettingsCoreAsync(current => PartialUpdateContract<PutActionGovernanceSettingsRequest>.Apply(current,
            PartialUpdateContract<PutActionGovernanceSettingsRequest>.Read(payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json), cancellationToken);

    private Task<UseCaseResponse> UpdateSettingsCoreAsync(Func<PutActionGovernanceSettingsRequest, PutActionGovernanceSettingsRequest> read, CancellationToken token)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            var before = await ReadActionGovernanceSettingsAsync(ct);
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, before.RowVersion);
            var intent = PartialUpdateContract<PutActionGovernanceSettingsRequest>.Describe(before, request, ConsoleUpdateExecution.Json, request.RequestedProperties);
            if (intent.ChangedProperties.Count == 0) return UseCaseResponse.Ok(await BuildActionGovernanceSettingsDtoAsync(ct));
            var audit = _audit ?? throw new InvalidOperationException("La configuración de gobierno requiere auditoría transaccional.");
            await UpsertSystemParameterAsync(GovernanceParameterKeys.AllowRequesterSelfApproval,
                request.AllowRequesterSelfApproval ? "true" : "false", "Boolean", "Políticas de gobierno",
                "Permite que la persona solicitante apruebe su propia solicitud en los flujos de gobierno.", ct);
            await audit.WriteAsync("Update", "ActionGovernanceSettings", null, before,
                new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(request.RowVersion), request.AllowRequesterSelfApproval },
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración", message: "Se actualizó la regla global de autoaprobación.");
            return UseCaseResponse.Ok(await BuildActionGovernanceSettingsDtoAsync(ct));
        }, token);

    private async Task<PutActionGovernanceSettingsRequest> ReadActionGovernanceSettingsAsync(CancellationToken token)
    {
        var parameter = await _db.SystemParameters.AsNoTracking().SingleOrDefaultAsync(value =>
            !value.IsDeleted && value.Key == GovernanceParameterKeys.AllowRequesterSelfApproval, token);
        var raw = parameter?.Value ?? "";
        return new()
        {
            RowVersion = parameter?.RowVersion ?? LogicalResourceVersion.Encode(0),
            AllowRequesterSelfApproval = raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1"
                || raw.Equals("si", StringComparison.OrdinalIgnoreCase) || raw.Equals("sí", StringComparison.OrdinalIgnoreCase)
        };
    }
}

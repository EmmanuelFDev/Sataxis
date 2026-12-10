using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService
{
    public Task<UseCaseResponse> CreateAsync(JsonElement payload, CancellationToken cancellationToken = default)
    {
        if (ValidateCreationPayload(payload) is { } validation)
            return Task.FromResult(validation);

        return ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            return await CreateCoreAsync(payload, ct);
        }, cancellationToken);
    }

    private static UseCaseResponse? ValidateOdbcCredentials(
        IReadOnlyDictionary<string, object?> options, IReadOnlyDictionary<string, string> secrets)
    {
        var effective = options.Where(pair => OdbcConnectorTransport.IsDefinitionProperty(pair.Key))
            .ToDictionary(pair => pair.Key, pair => ToText(pair.Value), StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { OdbcConnectorTransport.ConnectionStringKey, OdbcConnectorTransport.PasswordKey })
        {
            var secret = secrets.GetValueOrDefault(key);
            if (!IsSecretPlaceholder(secret)) effective[key] = secret!;
        }
        try { _ = OdbcConnectorTransport.BuildConnectionString(effective); }
        catch (InvalidOperationException error) { return UseCaseResponse.BadRequest(error.Message); }
        return null;
    }

    private static UseCaseResponse? ValidateCreationPayload(JsonElement payload)
    {
        if (string.IsNullOrWhiteSpace(GetString(payload, "code")) || string.IsNullOrWhiteSpace(GetString(payload, "name")))
            return UseCaseResponse.BadRequest("Código y nombre son obligatorios.");

        var type = (GetString(payload, "type") ?? TechnicalConnectionTypes.GenericRestApi).Trim();
        if (!SapRoleConnectionConfiguration.AppliesTo(type)) return null;

        var configuration = ReadPayloadConfiguration(payload);
        foreach (var property in payload.EnumerateObject())
            if (!StructuralKeys.Contains(property.Name)) configuration[property.Name] = ToObject(property.Value);
        var errors = SapRoleConnectionConfiguration.Validate(JsonSerializer.SerializeToElement(configuration)).ToArray();
        return errors.Length > 0
            ? UseCaseResponse.BadRequest(string.Join(" ", errors.Select(error => error.ErrorMessage)))
            : null;
    }
}

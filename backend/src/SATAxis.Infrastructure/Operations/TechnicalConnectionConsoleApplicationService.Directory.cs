using SATAxis.Application.Auth;
using System.ComponentModel.DataAnnotations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService
{
    private async Task<bool> ValidateDirectoryChangeAsync(TechnicalConnection connection, bool technicalChange,
        IReadOnlyDictionary<string, string>? secrets, string previousConfiguration, string previousType, CancellationToken token,
        bool validateOnly = false, bool authorizedModelApplication = false)
    {
        var state = await ExternalDirectoryConfiguration.ReadStateAsync(_db, token);
        if (state.ConnectionId != connection.PublicId) return false;
        if (!connection.Status.Equals("Active", StringComparison.OrdinalIgnoreCase)
            || connection.Type != TechnicalConnectionTypes.ActiveDirectoryLdap)
            throw new ValidationException(ExternalDirectoryConfiguration.SelectedConnectionMessage);
        if (!technicalChange) return false;
        var previous = new TechnicalConnection { Id = connection.Id, PublicId = connection.PublicId, Type = previousType,
            Status = "Active", ConfigurationJson = previousConfiguration };
        var previousOptions = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secrets, state, token, previous);
        var options = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secrets, state, token, connection, secrets);
        if (SameConnection(previousOptions, options) && previousOptions.BindPassword == options.BindPassword) return false;
        if (!authorizedModelApplication)
        {
            var evaluator = _permissions ?? (_currentUser is null ? null : new ResourcePermissionEvaluator(_db, _currentUser));
            if (evaluator is null) throw new UnauthorizedAccessException("Falta autorización para modificar la conexión usada para autenticar.");
            await evaluator.RequireAsync([TechnicalConnectionPermissions.UpdateAuthenticationConnection], token);
        }
        if (validateOnly || !state.Enabled) return true;
        await _directoryProbe.VerifyAsync(options, token);
        if (!SameConnection(previousOptions, options)) await ExternalDirectoryConfiguration.InvalidateSessionsAsync(_db, token);
        return true;
    }

    private static bool SameConnection(ActiveDirectoryOptions left, ActiveDirectoryOptions right)
        => string.Equals(left.Server, right.Server, StringComparison.OrdinalIgnoreCase) && left.Port == right.Port
            && left.UseSsl == right.UseSsl && left.TrustAllCertificates == right.TrustAllCertificates
            && string.Equals(left.AuthenticationType, right.AuthenticationType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.Domain, right.Domain, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.BindUser, right.BindUser, StringComparison.OrdinalIgnoreCase)
            && left.TimeoutSeconds == right.TimeoutSeconds;
}

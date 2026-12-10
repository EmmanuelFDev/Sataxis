using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class DashboardMetricsService : IDashboardMetricsService
{
    private readonly SataxisDbContext _db;

    public DashboardMetricsService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<object> GetInitialDashboardAsync(
        CancellationToken cancellationToken = default
    )
    {
        var activeEmploymentStatuses = ActiveEmploymentStatuses;
        var totalPersons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending).CountAsync(x => !x.IsDeleted, cancellationToken);
        var activePersons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending).CountAsync(x => !x.IsDeleted && activeEmploymentStatuses.Contains(x.EmploymentStatus ?? string.Empty), cancellationToken);
        var inactivePersons = Math.Max(0, totalPersons - activePersons);
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted, cancellationToken);
        var orphanAccounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted && x.PersonId == null, cancellationToken);
        var privilegedAccounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted && x.IsPrivileged, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted, cancellationToken);
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted, cancellationToken);
        var criticalPermissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted && (x.Criticality == "Critical" || x.Criticality == "Crítico" || x.Criticality == "Critico" || x.Criticality == "High"), cancellationToken);
        var workerThreads = await GetIntParameterAsync(new[] { "ExecutionQueueWorkerThreads" }, 0, cancellationToken);
        var certificationParallel = await GetIntParameterAsync(new[] { "ExecutionQueue.Queue.certification.MaxConcurrency" }, 0, cancellationToken);
        var remediationParallel = await GetIntParameterAsync(new[] { "ExecutionQueue.Queue.platform-remediation.MaxConcurrency" }, 0, cancellationToken);
        var pollingSeconds = await GetIntParameterAsync(new[] { "ExecutionQueuePollingSeconds" }, 0, cancellationToken);
        var lockMinutes = await GetIntParameterAsync(new[] { "ExecutionQueueLockMinutes" }, 0, cancellationToken);
        var queuePaused = await GetBoolParameterAsync(new[] { "ExecutionQueuePaused" }, false, cancellationToken);

        return new
        {
            product = "SATAxis",
            generatedAt = DateTimeOffset.UtcNow,
            people = new { totalPersons, activePersons, inactivePersons },
            access = new { accounts, orphanAccounts, privilegedAccounts, roles, permissions, criticalPermissions },
            catalog = new { technicalPlatforms, applications },
            dataQuality = new
            {
                accountsWithoutPerson = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted && x.PersonId == null, cancellationToken),
                systemsWithoutOwner = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().CountAsync(x => !x.IsDeleted && x.FunctionalOwnerPersonId == null && x.TechnicalOwnerPersonId == null && x.SecurityOwnerPersonId == null, cancellationToken)
            },
            worker = new
            {
                threads = workerThreads,
                certificationParallelExecutions = certificationParallel,
                remediationParallelExecutions = remediationParallel,
                pollingSeconds,
                lockMinutes,
                queuePaused
            }
        };
    }

    private static readonly string[] ActiveEmploymentStatuses =
    {
        "Active", "Activo", "Activa", "Enabled", "Habilitado", "Alta", "Current", "Vigente"
    };

    private async Task<int> GetIntParameterAsync(
        IEnumerable<string> keys,
        int fallback,
        CancellationToken cancellationToken
    )
    {
        var normalized = keys
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        if (normalized.Count == 0)
        {
            return fallback;
        }

        var rows = await _db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Key != null && normalized.Contains(x.Key.ToLower()))
            .Select(x => new { x.Key, x.Value })
            .ToListAsync(cancellationToken);

        foreach (var key in normalized)
        {
            var raw = rows.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))?.Value;
            if (TryParsePositiveInt(raw, out var parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }


    private async Task<bool> GetBoolParameterAsync(
        IEnumerable<string> keys,
        bool fallback,
        CancellationToken cancellationToken
    )
    {
        var normalized = keys
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        if (normalized.Count == 0)
        {
            return fallback;
        }

        var rows = await _db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Key != null && normalized.Contains(x.Key.ToLower()))
            .Select(x => new { x.Key, x.Value })
            .ToListAsync(cancellationToken);

        foreach (var key in normalized)
        {
            var raw = rows.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))?.Value;
            if (TryParseBool(raw, out var parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }

    private static bool TryParseBool(
        string? raw,
        out bool value
    )
    {
        value = false;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }
        var normalized = raw.Trim().ToLowerInvariant();
        if (bool.TryParse(normalized, out value))
        {
            return true;
        }
        switch (normalized)
        {
            case "1":
            case "si":
            case "sí":
            case "yes":
            case "activo":
            case "activa":
            case "enabled":
            case "habilitado":
            case "habilitada":
                value = true;
                return true;
            case "0":
            case "no":
            case "false":
            case "inactivo":
            case "inactiva":
            case "disabled":
            case "deshabilitado":
            case "deshabilitada":
                value = false;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParsePositiveInt(
        string? raw,
        out int value
    )
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }
        var normalized = raw.Trim().Replace(',', '.');
        if (int.TryParse(normalized, out var intValue) && intValue > 0)
        {
            value = intValue;
            return true;
        }
        if (decimal.TryParse(normalized, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var decimalValue) && decimalValue > 0)
        {
            value = (int)Math.Round(decimalValue);
            return value > 0;
        }
        return false;
    }
}


using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed class AdvancedDashboardService : IAdvancedDashboardService
{
    private readonly SataxisDbContext _db;

    public AdvancedDashboardService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<object> GetDashboardAsync(
        string dashboardCode,
        CancellationToken cancellationToken = default
    )
    {
        return new
        {
            dashboard = dashboardCode,
            version = "0.3.0",
            persons = await _db.Persons.CountAsync(cancellationToken),
            accounts = await _db.Accounts.CountAsync(cancellationToken),
            technicalPlatforms = await _db.TechnicalPlatforms.CountAsync(cancellationToken),
            applications = await _db.BusinessApplications.CountAsync(cancellationToken),
            certificationCampaigns = await _db.CertificationCampaigns.CountAsync(cancellationToken),
            accessDeviations = await _db.AccessDeviations.CountAsync(cancellationToken),
            accessRemediationTasks = await _db.AccessRemediationTasks.CountAsync(cancellationToken)
        };
    }
}

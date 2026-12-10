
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

public sealed class EnterpriseConnectorService : IEnterpriseConnectorService
{
    public Task<ConnectorTestResultDto> TestConfigurationAsync(
        EnterpriseConnectorTestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return Task.FromResult(new ConnectorTestResultDto(true, "Configuración aceptada en arquitectura Enterprise.", new Dictionary<string, object?> { ["type"] = request.ConnectorType, ["dryRun"] = request.DryRun }));
    }

    public Task<object> DescribeAsync(
        CancellationToken cancellationToken = default
    )
    {
        return Task.FromResult<object>(new { mode = "architecture", supported = new[] { "AD", "LDAP", "SQL", "Oracle", "SAP", "AS400", "Bantotal", "REST", "File" } });
    }
}

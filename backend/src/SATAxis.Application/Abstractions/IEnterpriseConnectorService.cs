using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IEnterpriseConnectorService
{
    Task<ConnectorTestResultDto> TestConfigurationAsync(
        EnterpriseConnectorTestRequest request,
        CancellationToken cancellationToken = default
    );

    Task<object> DescribeAsync(
        CancellationToken cancellationToken = default
    );
}

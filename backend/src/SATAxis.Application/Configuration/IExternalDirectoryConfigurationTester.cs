namespace SATAxis.Application.Configuration;

public interface IExternalDirectoryConfigurationTester
{
    Task<ExternalDirectoryTestResultDto> TestAsync(
        ExternalDirectoryTestRequest request,
        CancellationToken cancellationToken = default
    );

}

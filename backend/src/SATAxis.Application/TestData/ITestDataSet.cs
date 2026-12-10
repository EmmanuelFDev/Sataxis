using SATAxis.Application.Configuration;

namespace SATAxis.Application.TestData;

public interface ITestDataSet
{
    TestDataSetDefinition Definition { get; }
    Task<DemoDataStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<DemoDataStatusDto> LoadAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default);
    Task<DemoDataStatusDto> ActivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default);
    Task<DemoDataStatusDto> DeactivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default);
    Task<DemoDataStatusDto> RemoveAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default);
}

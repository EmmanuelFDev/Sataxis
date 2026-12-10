namespace SATAxis.Application.Configuration;

public sealed record DevelopmentDatabaseResetResultDto(
    int TablesCleared,
    int RowsDeleted,
    DemoDataStatusDto Demo
);

public interface IDevelopmentDatabaseResetService
{
    Task<DevelopmentDatabaseResetResultDto> ResetDatabaseAsync(
        Guid? preserveSysUserPublicId,
        CancellationToken cancellationToken = default
    );
}

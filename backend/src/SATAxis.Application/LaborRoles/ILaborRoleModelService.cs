using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public interface ILaborRoleModelService
{
    Task<LaborRoleModelReadModel?> GetAsync(
        Guid laborRoleId,
        CancellationToken cancellationToken = default
    );
    Task<LaborRoleModelReadModel> SaveAsync(
        Guid? laborRoleId,
        SaveLaborRoleModelRequest request,
        CancellationToken cancellationToken = default
    );

}

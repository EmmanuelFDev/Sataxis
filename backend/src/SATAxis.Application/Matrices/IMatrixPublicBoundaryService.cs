using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public interface IMatrixPublicBoundaryService
{
    Task<OperationResult<MatrixTemplate>> ResolveTemplateWriteAsync(
        SaveMatrixTemplateRequest request,
        CancellationToken cancellationToken = default
    );

    Task<MatrixTemplateResponse> ToTemplateResponseAsync(
        MatrixTemplate template,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixTemplateResponse>> ToTemplateResponsesAsync(
        IReadOnlyCollection<MatrixTemplate> templates,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<MatrixTemplateField>> ResolveTemplateFieldWriteAsync(
        SaveMatrixTemplateFieldRequest request,
        CancellationToken cancellationToken = default
    );

    Task<MatrixTemplateFieldResponse> ToTemplateFieldResponseAsync(
        MatrixTemplateField field,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<MatrixTemplateFieldResponse>> ToTemplateFieldResponsesAsync(
        IReadOnlyCollection<MatrixTemplateField> fields,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SecurityMatrix>> ResolveMatrixWriteAsync(
        SaveSecurityMatrixRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SecurityMatrixResponse> ToMatrixResponseAsync(
        SecurityMatrix matrix,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SecurityMatrixResponse>> ToMatrixResponsesAsync(
        IReadOnlyCollection<SecurityMatrix> matrices,
        CancellationToken cancellationToken = default
    );

    Task<SecurityMatrixVersionResponse> ToVersionResponseAsync(
        SecurityMatrixVersion version,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SecurityMatrixVersionResponse>> ToVersionResponsesAsync(
        IReadOnlyCollection<SecurityMatrixVersion> versions,
        CancellationToken cancellationToken = default
    );

    Task<SecurityMatrixRowResponse> ToRowResponseAsync(
        SecurityMatrixRow row,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SecurityMatrixRowResponse>> ToRowResponsesAsync(
        IReadOnlyCollection<SecurityMatrixRow> rows,
        CancellationToken cancellationToken = default
    );

    Task<SecurityMatrixApprovalResponse> ToApprovalResponseAsync(
        SecurityMatrixApproval approval,
        CancellationToken cancellationToken = default
    );

}

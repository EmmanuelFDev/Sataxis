using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class SecurityMatrixExportQueryService : ISecurityMatrixExportQueryService
{
    private readonly IApplicationDataSession _data;
    public SecurityMatrixExportQueryService(
        IApplicationDataSession data
    )
    {
        _data = data;
    }

    public async Task<SecurityMatrixExportData?> GetAsync(
        Guid matrixId,
        bool includeOriginalFile,
        CancellationToken cancellationToken = default
    )
    {
        var matrix = await _data.QueryAll<SecurityMatrix>().FirstOrDefaultAsync(x => x.PublicId == matrixId && !x.IsDeleted, cancellationToken);
        if (matrix is null)
        {
            return null;
        }
        MatrixOriginalFile? original = null;
        if (includeOriginalFile)
        {
            var batch = await _data.QueryAll<MatrixImportBatch>().Where(x => !x.IsDeleted && x.MatrixId == matrix.Id).OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(cancellationToken);
            if (batch is not null)
            {
                var file = await _data.QueryAll<MatrixImportFile>().Where(x => !x.IsDeleted && x.BatchId == batch.Id).OrderByDescending(x => x.UploadedAt).FirstOrDefaultAsync(cancellationToken);
                if (file is not null)
                {
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(file.ContentBase64 ?? string.Empty); }
                    catch (FormatException) { bytes = System.Text.Encoding.UTF8.GetBytes(file.ContentBase64 ?? string.Empty); }
                    if (bytes.Length > 0)
                    {
                        original = new MatrixOriginalFile(bytes, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
                    }
                }
            }
        }
        var rowQuery = _data.QueryAll<SecurityMatrixRow>().Where(x => !x.IsDeleted);
        var versionId = matrix.PublishedVersionId ?? matrix.CurrentVersionId;
        if (versionId.HasValue)
        {
            rowQuery = rowQuery.Where(x => x.SecurityMatrixVersionId == versionId.Value);
        }
        else
        {
            var versionIds = await _data.QueryAll<SecurityMatrixVersion>().Where(x => !x.IsDeleted && x.SecurityMatrixId == matrix.Id).Select(x => x.Id).ToListAsync(cancellationToken);
            rowQuery = rowQuery.Where(x => versionIds.Contains(x.SecurityMatrixVersionId));
        }
        var rows = await rowQuery.OrderBy(x => x.RowNumber).Take(50_000).ToListAsync(cancellationToken);
        return new SecurityMatrixExportData(matrix, rows, original);
    }
}

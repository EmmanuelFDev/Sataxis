using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SecurityMatrixExportData(
    SecurityMatrix Matrix,
    IReadOnlyList<SecurityMatrixRow> Rows,
    MatrixOriginalFile? OriginalFile
);

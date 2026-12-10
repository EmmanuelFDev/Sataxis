using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record MatrixOriginalFile(
    byte[] Content,
    string ContentType,
    string FileName
);

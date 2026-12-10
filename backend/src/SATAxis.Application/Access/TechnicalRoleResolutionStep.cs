using System.Security.Cryptography;
using System.Text;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

public sealed record TechnicalRoleResolutionStep(
    long TechnicalRoleId,
    string? RelationKindToNext
);

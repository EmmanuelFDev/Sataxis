using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed record TechnicalAccessSourceTarget(
    string TargetKind,
    long AccountId,
    long? ApplicationConnectorAccountRecipientId,
    long TargetId,
    TechnicalAccessAssignmentSourceContext Source
);

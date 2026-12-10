using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record RunSoDScanRequest(
    Guid? TechnicalPlatformId = null,
    Guid? BusinessApplicationId = null
);

using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ExtendAgileExpirationRequest(
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset NewExpirationAt,
    string? Reason
);

using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.PersonFunctions;

/// <summary>Fotografía completa de autoridades del borrador. Sólo utiliza identificadores públicos.</summary>
public sealed record PersonFunctionDraftRequest(
    string EntityType,
    Guid? EntityId,
    Guid? ParentId,
    IReadOnlyDictionary<string, Guid?> Functions,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom = null,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo = null,
    string Status = "Active");

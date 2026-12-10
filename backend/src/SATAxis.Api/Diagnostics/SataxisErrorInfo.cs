using System.Net;
using System.Text;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Api.Diagnostics;

public sealed record SataxisErrorInfo(
    string Code,
    string Module,
    string Severity,
    string UserMessage,
    string LogTitle,
    HttpStatusCode StatusCode,
    string? Field = null,
    int? RetryAfterSeconds = null,
    string? ConflictCause = null
);

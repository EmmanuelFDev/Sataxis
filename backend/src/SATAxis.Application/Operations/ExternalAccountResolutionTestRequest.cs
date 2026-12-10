using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ExternalAccountResolutionTestRequest(
    string AccountName,
    string ExternalAccountId = "",
    string Domain = ""
);

using SATAxis.Api.Middleware;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class RequestAuditPolicyTests
{
    private const string Id = "b483ad26-59d0-50cc-b7ad-5f09a7f0f987";

    [Theory]
    [InlineData("GET", "/api/persons/" + Id, 200, true)]
    [InlineData("GET", "/api/certificationcampaigns/" + Id + "/items", 200, true)]
    [InlineData("GET", "/api/auditlogs/export", 200, true)]
    [InlineData("GET", "/api/reports/download", 200, true)]
    [InlineData("GET", "/api/connectorruns/" + Id + "/logs", 200, true)]
    [InlineData("GET", "/api/certificationcampaigns/runs/" + Id, 200, true)]
    [InlineData("GET", "/api/costcenters/" + Id, 200, false)]
    [InlineData("GET", "/api/persons", 200, false)]
    [InlineData("GET", "/api/auditlogs", 200, false)]
    [InlineData("GET", "/api/executionqueue/logs", 200, false)]
    [InlineData("GET", "/api/executionqueue/" + Id, 200, false)]
    [InlineData("GET", "/api/executionqueue/summary", 200, false)]
    [InlineData("GET", "/api/executionqueue/logs", 500, true)]
    [InlineData("GET", "/api/costcenters/" + Id, 403, true)]
    [InlineData("POST", "/api/persons", 200, true)]
    [InlineData("POST", "/api/hubs/executionqueue/negotiate", 200, false)]
    [InlineData("POST", "/api/hubs/governedoperations/negotiate", 200, false)]
    [InlineData("POST", "/api/hubs/executionqueue/negotiate", 401, true)]
    [InlineData("POST", "/api/hubs/governedoperations/negotiate", 500, true)]
    [InlineData("OPTIONS", "/api/persons", 200, false)]
    [InlineData("GET", "/api/auth/me", 401, false)]
    [InlineData("GET", "/health", 500, false)]
    public void AuditsSensitiveReadsAndFailuresWithoutRoutineRefresh(
        string method, string path, int statusCode, bool expected)
    {
        Assert.Equal(expected, RequestAuditPolicy.ShouldAudit(method, path, statusCode));
    }
}

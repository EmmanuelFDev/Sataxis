using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Api.Middleware;
using SATAxis.Application.Abstractions;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class RequestAuditMiddlewareTests
{
    [Theory]
    [InlineData("validation", 400)]
    [InlineData("version", 409)]
    [InlineData("timeout", 503)]
    [InlineData("deadlock", 503)]
    [InlineData("cancelled", 408)]
    [InlineData("call", 500)]
    [InlineData("unexpected", 500)]
    public async Task FailureAuditMatchesTheFinalOuterResponse(string kind, int expectedStatus)
    {
        var writer = new CapturingAuditWriter();
        using var services = new ServiceCollection().AddSingleton<IAuditWriter>(writer).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        context.Request.Method = "PATCH";
        context.Request.Path = "/api/agile/roles/prueba/model";
        Exception failure = kind switch
        {
            "validation" => new InvalidOperationException("Valor inválido de prueba"),
            "version" => new DbUpdateConcurrencyException("Versión modificada"),
            "timeout" => new RegistrationReservationException(-1, "Recurso interno de prueba", 3, 4800),
            "deadlock" => new RegistrationReservationException(-3, "Recurso interno de prueba", 1, 10),
            "cancelled" => new RegistrationReservationException(-2, "Recurso interno de prueba", 1, 10),
            "call" => new RegistrationReservationException(-999, "Recurso interno de prueba", 1, 10),
            _ => new Exception("Fallo inesperado de prueba")
        };
        var middleware = new RequestAuditMiddleware(_ => throw failure,
            NullLogger<RequestAuditMiddleware>.Instance);
        var outer = new ErrorHandlingMiddleware(middleware.InvokeAsync, NullLogger<ErrorHandlingMiddleware>.Instance,
            new TestEnvironment(), new ConfigurationBuilder().Build());
        await outer.InvokeAsync(context);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Contains($"HTTP {expectedStatus}", Assert.Single(writer.HttpMessages));
        Assert.Equal(expectedStatus == 503 ? "1" : "", context.Response.Headers["Retry-After"].ToString());
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.DoesNotContain("Recurso interno", body);
    }

    [Fact]
    public async Task AuthorizationFailureIsAuditedEvenOnRoutineRead()
    {
        var writer = new CapturingAuditWriter();
        using var services = new ServiceCollection().AddSingleton<IAuditWriter>(writer).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "GET";
        context.Request.Path = "/api/executionqueue/logs";
        var middleware = new RequestAuditMiddleware(http =>
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }, NullLogger<RequestAuditMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal("Failed", writer.Result);
        Assert.Contains("HTTP 403", writer.Message);
    }

    [Theory]
    [InlineData(StatusCodes.Status200OK, "")]
    [InlineData(StatusCodes.Status401Unauthorized, "Failed")]
    public async Task SignalRNegotiationAuditsFailureButNotSuccessfulHandshake(int statusCode, string expectedResult)
    {
        var writer = new CapturingAuditWriter();
        using var services = new ServiceCollection().AddSingleton<IAuditWriter>(writer).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "POST";
        context.Request.Path = "/api/hubs/executionqueue/negotiate";
        var middleware = new RequestAuditMiddleware(http =>
        {
            http.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        }, NullLogger<RequestAuditMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedResult, writer.Result);
    }

    private sealed class CapturingAuditWriter : IAuditWriter
    {
        public string Result { get; private set; } = string.Empty;
        public string Message { get; private set; } = string.Empty;
        public List<string> HttpMessages { get; } = [];

        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success",
            string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null,
            string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            Result = result;
            Message = message ?? string.Empty;
            if (action.StartsWith("Http", StringComparison.Ordinal)) HttpMessages.Add(Message);
            return Task.CompletedTask;
        }
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Pruebas de auditoría";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

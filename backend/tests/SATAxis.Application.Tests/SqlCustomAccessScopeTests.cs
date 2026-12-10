using System.Reflection;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlCustomAccessScopeTests
{
    [Fact]
    public void IdentityNormalizesSpacesAndCaseWithoutAmbiguousSeparators()
    {
        Assert.Equal(SqlCustomAccessIdentity.Resolve("base", "codigo", "A"),
            SqlCustomAccessIdentity.Resolve(" BASE ", " CODIGO ", " a "));
        Assert.Equal(SqlCustomAccessIdentity.Resolve("base", "codigo", null),
            SqlCustomAccessIdentity.Resolve("base", "codigo", "  "));
        Assert.NotEqual(SqlCustomAccessIdentity.Resolve("base", "codigo", "A"),
            SqlCustomAccessIdentity.Resolve("base", "codigo", "B"));
        Assert.NotEqual(SqlCustomAccessIdentity.Resolve("base|codigo", "A", "B"),
            SqlCustomAccessIdentity.Resolve("base", "codigo|A", "B"));
        Assert.NotEqual(SqlCustomAccessIdentity.Resolve("base", "codigo", null),
            SqlCustomAccessIdentity.Resolve("base", "codigo", "A"));
        Assert.True(SqlCustomAccessIdentity.ScopeEquals(null, " "));
        Assert.False(SqlCustomAccessIdentity.ScopeEquals(null, "A"));
        Assert.Null(new TechnicalAccessResource { ExternalScope = "  " }.ExternalScope);
    }

    [Theory]
    [InlineData("SELECT N'@ResourceExternalScope'")]
    [InlineData("SELECT 1 -- @ResourceExternalScope")]
    [InlineData("SELECT 1 /* @ResourceExternalScope */")]
    [InlineData("SELECT [@ResourceExternalScope]")]
    [InlineData("SELECT \"@ResourceExternalScope\"")]
    [InlineData("SELECT @ResourceExternalScopeExtra")]
    public void CommentsLiteralsAndIdentifiersDoNotSatisfyScopeContract(string sql)
        => Assert.NotNull(SqlAccessScopeCommandValidator.Validate(sql));

    [Fact]
    public void TypedScopeParameterSatisfiesContract()
        => Assert.Null(SqlAccessScopeCommandValidator.Validate("SELECT 1 WHERE Scope=@resourceexternalscope"));

    [Theory]
    [InlineData("A", "A", "SqlCustomCommand", true)]
    [InlineData(" A ", "a", "SqlCustomCommand", true)]
    [InlineData("A", "B", "SqlCustomCommand", false)]
    [InlineData("A", null, "SqlCustomCommand", false)]
    [InlineData(null, "A", "SqlCustomCommand", false)]
    [InlineData(null, null, "SqlCustomCommand", true)]
    [InlineData("A", null, null, false)]
    [InlineData(null, null, null, false)]
    public void CustomObservationRequiresExactScopeAndMechanism(string? declared, string? observed, string? type, bool expected)
    {
        var resource = new TechnicalAccessResource { ExternalReference = "VENTAS", ExternalScope = declared,
            ExternalReferenceType = "SqlCustomCommand" };
        var observation = new ExternalSqlAccessObservation("cuenta", "APP", "VENTAS", "evidencia", type, observed);
        var method = typeof(ConnectorCaptureService).GetMethod("MatchesSqlResourceIdentity", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(expected, (bool)method.Invoke(null, [resource, observation])!);
    }
}

using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SqlReadOnlyStatementValidatorTests
{
    [Theory]
    [InlineData("SELECT TOP (1) UserName FROM dbo.Accesos")]
    [InlineData("SELECT UserName FROM dbo.Accesos ORDER BY UserName OFFSET 10 ROWS")]
    [InlineData("SELECT UserName FROM dbo.Accesos ORDER BY UserName OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY")]
    public void LimitedCustomInventoriesAreRejected(string sql)
    {
        Assert.Contains("debe devolver todos los accesos",
            SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(sql));
    }

    [Fact]
    public void InventoryAliasesAndLiteralsContainingLimitWordsRemainValid()
    {
        Assert.Null(SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(
            "SELECT [TOP], N'OFFSET FETCH' AS Etiqueta FROM dbo.Accesos"));
    }

    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("WITH source AS (SELECT 1 AS Value) SELECT Value FROM source;")]
    [InlineData("SELECT 'DROP TABLE', [UPDATE]")]
    public void ReadOnlyStatementsAreAccepted(
        string sql
    )
    {
        var error = SqlReadOnlyStatementValidator.Validate(sql);

        Assert.Null(error);
    }

    [Theory]
    [InlineData(
        "SELECT 1 -- comentario",
        "No se admiten comentarios SQL en consultas operativas."
    )]
    [InlineData(
        "SELECT 1; SELECT 2",
        "No se admiten lotes ni varias sentencias SQL."
    )]
    [InlineData(
        "UPDATE Account SET Enabled = 1",
        "La consulta debe comenzar con SELECT o WITH."
    )]
    [InlineData(
        "SELECT * INTO #resultado FROM Account",
        "La consulta contiene una operación que puede modificar estado o ejecutar código."
    )]
    public void UnsafeStatementsAreRejectedWithTheExistingReason(
        string sql,
        string expectedError
    )
    {
        var error = SqlReadOnlyStatementValidator.Validate(sql);

        Assert.Equal(
            expectedError,
            error
        );
    }
}

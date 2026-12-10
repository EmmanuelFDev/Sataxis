using SATAxis.Application.Common;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccentInsensitiveTextTests
{
    [Theory]
    [InlineData("Configuración técnica", "configuracion")]
    [InlineData("ÁRBOL DE APLICACIONES", "arbol")]
    [InlineData("José Pérez", "jose perez")]
    public void ContainsIgnoresAccentsAndCase(string value, string search)
    {
        Assert.True(AccentInsensitiveText.Contains(value, search));
    }

    [Fact]
    public void SpanishEnyeRemainsDistinctFromN()
    {
        Assert.False(AccentInsensitiveText.Contains("año", "ano"));
        Assert.False(AccentInsensitiveText.Equals("año", "ano"));
    }
}

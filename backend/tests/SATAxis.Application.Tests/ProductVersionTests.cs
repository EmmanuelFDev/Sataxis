using SATAxis.Application.Common;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ProductVersionTests
{
    [Theory]
    [InlineData("1.0.0")]
    [InlineData("2.0.0")]
    public void InstalledProductIsIndependentFromComponentAssembly(string product)
    {
        var path = Path.Combine(Path.GetTempPath(), "sataxis-version-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            File.WriteAllText(Path.Combine(path, "product-version.json"), "{\"version\":\"" + product + "\"}");
            Assert.Equal(product, ProductVersion.ReadProductVersion(path));
        }
        finally { Directory.Delete(path, true); }
    }

    [Theory]
    [InlineData("{\"version\":\"2.0.0.1\"}")]
    [InlineData("{\"version\":\"01.0.0\"}")]
    public void InvalidInstalledProductCannotSilentlyBecomeComponentVersion(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "sataxis-version-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            File.WriteAllText(Path.Combine(path, "product-version.json"), json);
            Assert.Throws<InvalidDataException>(() => ProductVersion.ReadProductVersion(path));
        }
        finally { Directory.Delete(path, true); }
    }
}

using SATAxis.Infrastructure.Auth;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PasswordHasherSecurityTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new();

    [Fact]
    public void ValidHashRoundTripsAndRejectsWrongPassword()
    {
        var hash = _hasher.HashPassword("Correcta-SATAxis-9!");

        Assert.True(_hasher.VerifyPassword("Correcta-SATAxis-9!", hash));
        Assert.False(_hasher.VerifyPassword("Incorrecta-SATAxis-9!", hash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PBKDF2-SHA256")]
    [InlineData("PBKDF2-SHA256.no-numero.AA==.AA==")]
    [InlineData("PBKDF2-SHA256.999999999.AA==.AA==")]
    [InlineData("PBKDF2-SHA256.600000.no-es-base64.no-es-base64")]
    [InlineData("PBKDF2-SHA1.600000.AAAAAAAAAAAAAAAAAAAAAA==.AAAAAAAAAAAAAAAAAAAAAA==")]
    public void MalformedOrUnsafeHashesFailClosed(string storedHash)
    {
        Assert.False(_hasher.VerifyPassword("Cualquier-clave-9!", storedHash));
    }

    [Fact]
    public void OversizedPasswordAndEncodedHashAreRejectedWithoutExpensiveDerivation()
    {
        var oversizedPassword = new string('A', 1_025);
        var oversizedHash = "PBKDF2-SHA256.600000." + new string('A', 600);

        Assert.Throws<ArgumentException>(() => _hasher.HashPassword(oversizedPassword));
        Assert.False(_hasher.VerifyPassword(oversizedPassword, "PBKDF2-SHA256.600000.AA==.AA=="));
        Assert.False(_hasher.VerifyPassword("Cualquier-clave-9!", oversizedHash));
    }
}

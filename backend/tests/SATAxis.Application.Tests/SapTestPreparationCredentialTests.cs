using SATAxis.Sap.Contracts;
using SATAxis.Sap.TestDataSetup;

namespace SATAxis.Application.Tests;

public sealed class SapTestPreparationCredentialTests
{
    [Theory]
    [InlineData("SVC_SATAXIS", "Direct")]
    [InlineData("OTRO_SERVICIO", "Direct")]
    [InlineData("SAP*", "Direct")]
    [InlineData("SVC_SATAXIS", "LoadBalanced")]
    [InlineData("OTRO_SERVICIO", "LoadBalanced")]
    [InlineData("SAP*", "LoadBalanced")]
    public void AuthorizedIdesAcceptsConfiguredUsersWithoutRequiringAccountCreation(string username, string mode)
    {
        var settings = Settings();
        settings.Username = username;
        settings.Mode = mode;
        SapTestConnectionValidation.Validate(settings);
        Assert.Equal(username, settings.Username);
        Assert.Equal("secreto-de-servicio-sintético", settings.Password);
    }

    [Theory]
    [InlineData("client")]
    [InlineData("host")]
    [InlineData("systemNumber")]
    [InlineData("messageServer")]
    [InlineData("systemId")]
    [InlineData("group")]
    public void AdministrativeCredentialCannotExpandTheAuthorizedSapDestination(string changed)
    {
        var settings = Settings();
        switch (changed)
        {
            case "client": settings.Client = "100"; break;
            case "host": settings.ApplicationServer = "otro-servidor"; break;
            case "systemNumber": settings.SystemNumber = "01"; break;
            case "messageServer": settings.Mode = "LoadBalanced"; settings.MessageServer = "otro-servidor"; break;
            case "systemId": settings.Mode = "LoadBalanced"; settings.SystemId = "PRD"; break;
            case "group": settings.Mode = "LoadBalanced"; settings.LogonGroup = "PUBLIC"; break;
        }
        using var preparation = new SapPreparationCredential { Username = "ADMIN_PRUEBA", Password = "administrativa-sintética" };
        preparation.Validate(readOnly: false);
        var error = Assert.Throws<InvalidOperationException>(() => SapTestConnectionValidation.Validate(settings));
        Assert.DoesNotContain(settings.Password, error.Message);
        Assert.Equal("SVC_SATAXIS", settings.Username);
    }

    [Theory]
    [InlineData("", "contraseña", "usuario")]
    [InlineData("SVC_SATAXIS", "", "contraseña protegida")]
    public void MissingServiceAuthenticationHasItsOwnDiagnostic(string username, string password, string diagnostic)
    {
        var settings = Settings();
        settings.Username = username;
        settings.Password = password;
        Assert.Contains(diagnostic, Assert.Throws<InvalidOperationException>(
            () => SapTestConnectionValidation.Validate(settings)).Message);
    }

    [Fact]
    public async Task PrivateCredentialProtocolPreservesUnicodeAndDoesNotReplaceServiceAuthentication()
    {
        var settings = Settings();
        using var original = new SapPreparationCredential { Username = "ADMIN_PRUEBA", Password = "Sintética-á-漢字-!" };
        using var stream = new MemoryStream();
        await SapBridgeProtocol.WriteAsync(stream, original);
        stream.Position = 0;
        using var received = await SapBridgeProtocol.ReadAsync<SapPreparationCredential>(stream);
        received.Validate(readOnly: false);
        Assert.Equal(original.Username, received.Username);
        Assert.Equal(original.Password, received.Password);
        Assert.Equal("Fallo: [protegido]", received.Redact("Fallo: " + received.Password));
        received.Dispose();
        Assert.Empty(received.Password);
        Assert.Empty(received.Username);
        Assert.Equal("SVC_SATAXIS", settings.Username);
        Assert.Equal("secreto-de-servicio-sintético", settings.Password);
    }

    [Fact]
    public void ReadOnlyModeDoesNotRequireOrAcceptAnAdministrativeCredential()
    {
        using var credential = new SapPreparationCredential();
        credential.Validate(readOnly: true);
        Assert.Throws<InvalidOperationException>(() => credential.Validate(readOnly: false));
        credential.Username = "ADMIN_PRUEBA";
        credential.Password = "administrativa-sintética";
        Assert.Throws<InvalidOperationException>(() => credential.Validate(readOnly: true));
    }

    [Theory]
    [InlineData("ABC12345", "ABC12345xyz")]
    [InlineData("ABC12345xyz", "ABC12345")]
    public void ErrorRedactionDoesNotLeakASuffixWhenPasswordsOverlap(string adminPassword, string servicePassword)
    {
        using var credential = new SapPreparationCredential { Username = "ADMIN_PRUEBA", Password = adminPassword };
        Assert.Equal("[protegido] / [protegido]", credential.Redact(adminPassword + " / " + servicePassword, servicePassword));
    }

    [Theory]
    [InlineData("EQUIPO\\administrador")]
    [InlineData(".\\administrador")]
    public void WindowsQualifiedIdentityIsRejectedBeforeCallingSap(string username)
    {
        using var credential = new SapPreparationCredential { Username = username, Password = "sintética" };
        Assert.Contains("sólo el usuario SAP", Assert.Throws<InvalidOperationException>(() => credential.Validate(readOnly: false)).Message);
    }

    private static SapConnectionSettings Settings() => new()
    {
        Mode = "Direct", ApplicationServer = "128.128.10.69", SystemNumber = "00",
        MessageServer = "128.128.10.69", SystemId = "R01", LogonGroup = "ZSATAXIS",
        Client = "000", Language = "ES", Username = "SVC_SATAXIS", Password = "secreto-de-servicio-sintético"
    };
}

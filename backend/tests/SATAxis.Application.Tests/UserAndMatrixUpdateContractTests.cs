using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class UserAndMatrixUpdateContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("password")]
    [InlineData("passwordConfirmation")]
    [InlineData("passwordHash")]
    [InlineData("userType")]
    [InlineData("authenticationSource")]
    [InlineData("directoryDomain")]
    [InlineData("isBootstrapUser")]
    [InlineData("sysRoles")]
    [InlineData("sysGroups")]
    [InlineData("allowLocalPasswordFallback")]
    public void UserProfileRejectsAuthenticationAndRelationships(string property) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutSysUserRequest>>(Patch(property), Json));

    [Theory]
    [InlineData("code")]
    [InlineData("sortOrder")]
    [InlineData("securityMatrices")]
    [InlineData("isDeleted")]
    public void GroupProfileDoesNotExposeServerOwnedFields(string property) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutMatrixGroupRequest>>(Patch(property), Json));

    [Theory]
    [InlineData("technicalPlatform")]
    [InlineData("businessApplication")]
    [InlineData("isDeleted")]
    public void TemplateProfileDoesNotExposeItsSubresource(string property) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutMatrixTemplateRequest>>(Patch(property), Json));

    [Fact]
    public void UserProfilePreservesOmittedFieldsAndAcceptsFalseAndNull()
    {
        var original = new PutSysUserRequest { RowVersion = new byte[8], SysGroupCollectionVersion = new byte[32], SysRoleCollectionVersion = new byte[32], Username = "usuario", Email = "correo", DisplayName = "Nombre", IsActive = true, PersonId = Guid.NewGuid() };
        var patch = JsonSerializer.Deserialize<PatchRequest<PutSysUserRequest>>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"isActive\":false,\"personId\":null}}", Json)!;
        var merged = PartialUpdateContract<PutSysUserRequest>.Apply(original, patch, Json);
        Assert.False(merged.IsActive);
        Assert.Null(merged.PersonId);
        Assert.Equal(original.Username, merged.Username);
        Assert.Equal(original.Email, merged.Email);
        Assert.Equal(original.DisplayName, merged.DisplayName);
        Assert.True(original.IsActive);
        Assert.NotNull(original.PersonId);
        Assert.Equal(new[] { "isActive", "personId" }, patch.RequestedProperties);
    }

    [Fact]
    public void TemplateFieldSelectionIsTypedAndRejectsProtectedChildProperties()
    {
        var valid = JsonSerializer.Deserialize<PatchRequest<PutMatrixTemplateRequest>>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"fields\":[]}}", Json);
        Assert.Equal(new[] { "fields" }, valid!.RequestedProperties);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PutMatrixTemplateRequest>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"code\":\"T\",\"name\":\"T\",\"description\":\"\",\"matrixType\":\"ByUser\",\"technicalPlatformId\":null,\"businessApplicationId\":null,\"fields\":[{\"internalName\":\"campo\",\"displayName\":\"Campo\",\"fieldType\":\"Text\",\"isRequired\":false,\"sortOrder\":1,\"description\":\"\",\"isDeleted\":true}]}" , Json));
    }

    [Fact]
    public void AuthenticationCommandTextDoesNotExposeSecrets()
    {
        var command = new PutSysUserAuthenticationRequest { Password = "Ficticia-123!", PasswordConfirmation = "Ficticia-123!" };
        Assert.DoesNotContain("Ficticia-123!", command.ToString());
        Assert.DoesNotContain("Ficticia-123!", command.ToSaveRequest().ToString());
    }

    private static string Patch(string property) => "{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"" + property + "\":null}}";
}

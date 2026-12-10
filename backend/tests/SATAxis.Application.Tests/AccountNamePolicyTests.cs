using SATAxis.Application.AccountDiscovery;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountNamePolicyTests
{
    private static readonly IReadOnlyDictionary<string, string?> Person = new Dictionary<string, string?>
    {
        ["EmployeeNumber"] = "00123", ["FirstName"] = "Juan", ["LastName"] = "Perez",
        ["Email"] = "juan@example.test", ["MainAccountName"] = "nova\\jperez"
    };

    [Fact]
    public void LogicalAccountNamePreservesLiteralTransformsAndCase()
    {
        var template = AccountNamePolicyTemplate.Parse(new("{{Lower(Left(FirstName,1))}}{{LastName}}_{{EmployeeNumber}}"));
        Assert.Equal("jPerez_00123", template.BindLogicalAccountName(Person));
    }

    [Theory]
    [InlineData("*{{EmployeeNumber}}*")]
    [InlineData("{{Regex(\"[a-z]\")}}{{LastName}}")]
    [InlineData(" {{EmployeeNumber}}")]
    public void LogicalAccountNameRejectsPatternsAndUnrepresentableNames(string expression)
        => Assert.Throws<AccountNamePolicyException>(() => AccountNamePolicyTemplate.Parse(new(expression)).BindLogicalAccountName(Person));

    [Theory]
    [InlineData("{{EmployeeNumber}}", "00123", true)]
    [InlineData("{{EmployeeNumber}}", "123", false)]
    [InlineData("{{EmployeeNumber}}", "X00123", false)]
    [InlineData("*{{EmployeeNumber}}*", "x00123_admin", true)]
    [InlineData("X{{EmployeeNumber}}", "X00123", true)]
    [InlineData("?{{EmployeeNumber}}", "X00123", true)]
    [InlineData("?{{EmployeeNumber}}", "XY00123", false)]
    [InlineData("_{{EmployeeNumber}}", "X00123", false)]
    [InlineData("_{{EmployeeNumber}}", "_00123", true)]
    [InlineData("{{Left(FirstName, 1)}}{{LastName}}", "JPerez", true)]
    [InlineData("{{LastName}}{{Right(FirstName, 3)}}", "Perezuan", true)]
    [InlineData("nova\\{{Lower(Left(FirstName,1))}}{{Lower(LastName)}}", "nova\\jperez", true)]
    [InlineData("{{MainAccountName}}_admin", "nova\\jperez_admin", true)]
    [InlineData("{{PadLeft(EmployeeNumber,8,\"0\")}}", "00000123", true)]
    [InlineData("{{PadRight(EmployeeNumber,7,\"X\")}}", "00123XX", true)]
    [InlineData("{{Left(FirstName,Len(FirstName))}}", "Juan", true)]
    [InlineData("{{Regex(\"[a-z]\")}}{{LastName}}", "jPerez", true)]
    [InlineData("{{Regex(\"[a-z]\")}}{{LastName}}", "jjPerez", false)]
    [InlineData("{{Regex(\"(?<letra>[a-z])\\k<letra>\")}}{{LastName}}", "jjPerez", true)]
    [InlineData("{{Regex(\"(?=j)j\")}}{{LastName}}", "jPerez", true)]
    [InlineData("{{Regex(\"(?x) [a-z] # comentario\")}}{{LastName}}", "jPerez", true)]
    [InlineData("{{Regex(\"(?x:[a-z])\")}}{{LastName}}", "jPerez", true)]
    [InlineData("{{Regex(\"[[](?x)# comentario\")}}{{LastName}}", "[Perez", true)]
    [InlineData("{{Regex(\"(?:x|y){1,3}\")}}{{LastName}}", "xyPerez", true)]
    [InlineData("{{Regex(\"[0-9]+\")}}{{LastName}}", "123Perez\n", false)]
    [InlineData("?{{LastName}}", "👩‍💻Perez", true)]
    [InlineData("?{{LastName}}", "éPerez", true)]
    [InlineData("??{{LastName}}", "👩‍💻Perez", false)]
    public void MatchesFullNameWithCanonicalLanguage(string expression, string account, bool expected)
        => Assert.Equal(expected, Matcher(expression).IsMatch(account));

    [Theory]
    [InlineData("{{eMpLoYeEnUmBeR}}", "00123")]
    [InlineData("{{email}}", "juan@example.test")]
    [InlineData("{{mainaccountname}}", "nova\\jperez")]
    [InlineData("{{lEfT(firstname,1)}}{{LASTNAME}}", "JPerez")]
    [InlineData("{{rIGHT(FIRSTNAME,3)}}", "uan")]
    [InlineData("{{pADlEFT(employeeNumber,7,\"0\")}}", "0000123")]
    [InlineData("{{pADrIGHT(employeeNumber,7,\"0\")}}", "0012300")]
    [InlineData("{{LOWER(firstNAME)}}", "juan")]
    [InlineData("{{upper(lastNAME)}}", "PEREZ")]
    [InlineData("{{tRIM(firstName)}}", "Juan")]
    [InlineData("{{removediacritics(lastName)}}", "Perez")]
    [InlineData("{{rEPLACE(firstName,\"J\",\"X\")}}", "Xuan")]
    [InlineData("{{left(firstName,lEN(firstName))}}", "Juan")]
    [InlineData("{{rEGEX(\"[a-z]\")}}{{lastName}}", "jPerez")]
    public void IdentifiersIgnoreCaseEvenWhenAccountComparisonIsCaseSensitive(string expression, string account)
        => Assert.True(Matcher(expression, true).IsMatch(account));

    [Fact]
    public void RequiredVariablesAndEvidenceKeepCanonicalNames()
    {
        var template = AccountNamePolicyTemplate.Parse(new("{{mainaccountname}}{{FIRSTNAME}}{{firstname}}"));
        Assert.Equal(new[] { "FirstName", "MainAccountName" }, template.RequiredVariables.OrderBy(x => x));
        var pattern = template.Bind(Person);
        Assert.Equal(new[] { "FirstName", "MainAccountName" }, pattern.Inputs.Keys.OrderBy(x => x));
        Assert.False(Matcher("{{lastname}}", true).IsMatch("PEREZ"));
    }

    [Theory]
    [InlineData("{{*EmployeeNumber*}}")]
    [InlineData("{{_NroLegajo}}")]
    [InlineData("{{Documento}}")]
    [InlineData("{{NroLegajo}}")]
    [InlineData("{{Nombre}}")]
    [InlineData("{{Apellido}}")]
    [InlineData("{{Correo}}")]
    [InlineData("{{len(firstname)}}")]
    [InlineData("{{regex(lastname)}}")]
    [InlineData("{{Left(FirstName)}}")]
    [InlineData("{{Left(FirstName,-1)}}")]
    [InlineData("{{Len(FirstName)}}")]
    [InlineData("{{Regex(LastName)}}")]
    [InlineData("{{Left(FirstName,99999999999999)}}")]
    [InlineData("{{FirstName}")]
    [InlineData("{{Regex(\".*\")}}")]
    [InlineData("admin_*")]
    public void RejectsInvalidTemplates(string expression)
        => Assert.Throws<AccountNamePolicyException>(() => AccountNamePolicyTemplate.Parse(new(expression)));

    [Theory]
    [InlineData("{{Left(FirstName,0)}}_*")]
    [InlineData("{{Left(FirstName,LastName)}}")]
    [InlineData("{{PadLeft(FirstName,10,\"xy\")}}")]
    [InlineData("{{Replace(FirstName,\"\",\"x\")}}")]
    public void RejectsInvalidValuesWithoutProducingBroadPattern(string expression)
        => Assert.Throws<AccountNamePolicyException>(() => AccountNamePolicyTemplate.Parse(new(expression)).Bind(Person));

    [Fact]
    public void CaseSettingAndNativeInlineOptionsAreHonored()
    {
        Assert.True(Matcher("{{LastName}}").IsMatch("PEREZ"));
        Assert.False(Matcher("{{LastName}}", true).IsMatch("PEREZ"));
        Assert.True(Matcher("{{Regex(\"(?i)j\")}}{{LastName}}", true).IsMatch("JPerez"));
        Assert.False(Matcher("{{Regex(\"(?-i)j\")}}{{LastName}}", false).IsMatch("JPerez"));
        Assert.False(Matcher("{{Regex(\"(?i)j\")}}{{LastName}}", true).IsMatch("JPEREZ"));
    }

    [Fact]
    public void PersonalDataNeverBecomesRegexOrWildcardSyntax()
    {
        var values = new Dictionary<string, string?> { ["LastName"] = "a.*(?i){{FirstName}}" };
        var pattern = AccountNamePolicyTemplate.Parse(new("{{LastName}}", true)).Bind(values);
        var matcher = new AccountNamePatternMatcher(pattern, TimeSpan.FromMilliseconds(100));
        Assert.True(matcher.IsMatch(values["LastName"]!));
        Assert.False(matcher.IsMatch("anything"));
        Assert.Equal(values["LastName"], pattern.Inputs["LastName"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingMainAccountIsErrorAndNeverEmptyOrAnotherVariable(string? main)
    {
        var values = Person.ToDictionary(x => x.Key, x => x.Value);
        values["MainAccountName"] = main;
        var error = Assert.Throws<AccountNamePolicyException>(() =>
            AccountNamePolicyTemplate.Parse(new("{{mAINaCCOUNTnAME}}_admin")).Bind(values));
        Assert.Contains("MainAccountName", error.Message);
        Assert.NotNull(AccountNamePolicyTemplate.Parse(new("{{FirstName}}")).Bind(values));
    }

    [Fact]
    public void FunctionsUseTextElementsAndExplicitTransforms()
    {
        var values = new Dictionary<string, string?> { ["FirstName"] = "👩‍💻Ana", ["LastName"] = "Pérez" };
        var pattern = AccountNamePolicyTemplate.Parse(new("{{Left(FirstName,1)}}{{RemoveDiacritics(LastName)}}")).Bind(values);
        Assert.True(new AccountNamePatternMatcher(pattern, TimeSpan.FromMilliseconds(100)).IsMatch("👩‍💻Perez"));
        Assert.True(Matcher("{{LastName}}").IsMatch("Pérez"));
    }

    [Fact]
    public void NameComparisonIgnoresAccentsWithoutChangingCaseSensitivity()
    {
        var values = new Dictionary<string, string?> { ["FirstName"] = "Ana", ["LastName"] = "Fernández" };
        var expression = "{{Left(FirstName,1)}}{{LastName}}";
        var insensitive = new AccountNamePatternMatcher(
            AccountNamePolicyTemplate.Parse(new(expression)).Bind(values), TimeSpan.FromMilliseconds(100));
        var sensitive = new AccountNamePatternMatcher(
            AccountNamePolicyTemplate.Parse(new(expression, true)).Bind(values), TimeSpan.FromMilliseconds(100));

        Assert.True(insensitive.IsMatch("afernandez"));
        Assert.True(sensitive.IsMatch("AFernandez"));
        Assert.False(sensitive.IsMatch("afernandez"));
        Assert.True(Matcher("{{Regex(\"Pér[eé]z\")}}{{FirstName}}").IsMatch("PerezJuan"));
        Assert.True(Matcher("{{Regex(\"PEÑA\")}}{{FirstName}}").IsMatch("peñaJuan"));
        Assert.False(Matcher("{{Regex(\"PEÑA\")}}{{FirstName}}").IsMatch("penaJuan"));
    }

    private static AccountNamePatternMatcher Matcher(string expression, bool sensitive = false)
        => new(AccountNamePolicyTemplate.Parse(new(expression, sensitive)).Bind(Person), TimeSpan.FromMilliseconds(100));
}

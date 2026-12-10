using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TestDataPublicIdsTests
{
    [Fact]
    public void NamespaceAndCanonicalFormatAreStable()
    {
        Assert.Equal(new Guid("940256a4-5b75-5550-b1a9-c3137d644769"), TestDataPublicIds.NamespaceId);
        Assert.Equal(
            "sataxis:test-data:person:17:sataxis-test-0001",
            TestDataPublicIds.CanonicalName("Person", "SATAXIS-TEST-0001"));
        Assert.Equal(
            "sataxis:test-data:personorganizationalassignment:17:sataxis-test-0001:22:sucursal_pr1_sucursal1:10:pos_cajero",
            TestDataPublicIds.CanonicalName(
                "PersonOrganizationalAssignment",
                "SATAXIS-TEST-0001",
                "SUCURSAL_PR1_SUCURSAL1",
                "POS_CAJERO"));
        Assert.Equal("sataxis:test-data:company:5:área", TestDataPublicIds.CanonicalName("Company", "ÁREA"));
    }

    [Fact]
    public void SameIdentityIsRepeatableAndDifferentIdentitiesDoNotCollide()
    {
        var first = TestDataPublicIds.For<Person>("SATAXIS-TEST-0001");
        var second = TestDataPublicIds.For<Person>("SATAXIS-TEST-0001");

        Assert.Equal(first, second);
        Assert.NotEqual(first, TestDataPublicIds.For<Person>("SATAXIS-TEST-0002"));
        Assert.NotEqual(first, TestDataPublicIds.For<Company>("SATAXIS-TEST-0001"));
        Assert.NotEqual(
            TestDataPublicIds.For<OrganizationUnitPosition>("OU-1", "POS-1"),
            TestDataPublicIds.For<OrganizationUnitPosition>("POS-1", "OU-1"));
    }

    [Fact]
    public void NormalizationCollapsesWhitespaceCasingAndUnicodeComposition()
    {
        var normalized = TestDataPublicIds.For<Company>(" banco   federal ", "área central");
        var equivalent = TestDataPublicIds.For<Company>("BANCO\tFEDERAL", "a\u0301rea\r\ncentral");

        Assert.Equal(normalized, equivalent);
    }

    [Fact]
    public void GeneratedIdentifiersUseUuidVersionFiveAndRfcVariant()
    {
        var compact = TestDataPublicIds.For<Person>("SATAXIS-TEST-0001").ToString("N");

        Assert.Equal('5', compact[12]);
        Assert.Contains(compact[16], new[] { '8', '9', 'a', 'b' });
    }

    [Fact]
    public void GoldenIdentifiersRemainExact()
    {
        Assert.Equal(new Guid("c9ea8b74-5ab7-50be-8b9f-7892ba8f2ed1"), TestDataPublicIds.For<Company>("SATAXIS-TEST-COMPANY"));
        Assert.Equal(new Guid("0a7d35cd-a284-5bef-a84f-e0536386f247"), TestDataPublicIds.For<Person>("SATAXIS-TEST-0001"));
        Assert.Equal(new Guid("78f76210-e554-54d0-b32a-f03bf18f3f82"), TestDataPublicIds.For<Position>("POS_CAJERO"));
        Assert.Equal(new Guid("15d306ec-b988-5ce5-9a97-e9b7aacbaddf"), TestDataPublicIds.For<LaborRole>("RLAB_CAJERO"));
        Assert.Equal(new Guid("339c4484-2472-58d4-aa28-ec6e0b46d164"), TestDataPublicIds.For<SysRole>("CERTIFIER"));
        Assert.Equal(new Guid("6870a79c-7772-57cd-a9a7-b34ff2ecc8c5"), TestDataPublicIds.For<SysGroup>("SATAXIS_CERTIFIERS"));
        Assert.Equal(new Guid("279890d5-76fb-57f9-9bad-315374b04d5f"), TestDataPublicIds.For<SysUser>("admin"));
        Assert.Equal(new Guid("80f538d4-2a6f-51ab-ac93-c95b5bbe315d"), TestDataPublicIds.For<AccessGovernancePolicy>("SATAXIS-TEST-ACCESS-GOVERNANCE"));
        Assert.Equal(new Guid("88a20c92-6838-59b5-8f8a-6ad1b88c6d2b"), TestDataPublicIds.For<ActionGovernancePolicy>("SATAXIS-TEST-ACTION-GOVERNANCE"));
        Assert.Equal(new Guid("1f3d404f-1949-5d17-a430-610634c7215e"), TestDataPublicIds.For<MatrixTemplate>("SATAXIS-TEST-MATRIX-TEMPLATE"));
        Assert.Equal(new Guid("134b76e9-296b-5d6c-9d02-11b9cc762165"), TestDataPublicIds.For<PersonAdditionalLaborRoleAssignment>("SATAXIS-TEST-0001", "RLAB_CAJERO"));
        Assert.Equal(new Guid("fac4a282-6481-507c-aed7-cc63ba4636c5"), TestDataPublicIds.For<ReportDefinition>("SATAXIS-TEST-REPORT"));
        Assert.Equal(new Guid("e03f4a7d-90c5-5f9c-9da3-159fe49ba664"), TestDataPublicIds.For<ScheduledJob>("SATAXIS-TEST-SCHEDULED-JOB"));
        Assert.Equal(new Guid("1b633e75-6a8b-567e-b5f5-5b62a93ed704"), TestDataPublicIds.For<SoDRule>("SATAXIS-TEST-SOD-RULE"));
        Assert.Equal(new Guid("662cc4d2-c1f1-5c43-9fb8-15178028444a"), TestDataPublicIds.For<AccountTechnicalRoleAssignment>("PLAT_WINDOWS_AD", "fgarcia", "SATAXIS-TEST-APP-CORE", "SATAXIS-TEST-CORE-ROLE-ADMIN"));
        Assert.Equal(new Guid("92987c2f-4281-565f-9eba-46dbaabc684c"), TestDataPublicIds.For<AccountTechnicalPermissionAssignment>("PLAT_WINDOWS_AD", "ccastro", "SATAXIS-TEST-APP-CORE", "SATAXIS-TEST-CORE-PERM-EXPORT"));
    }

    [Fact]
    public void DocumentedPeopleAndRelationsAreUniqueAndRepeatable()
    {
        var firstPeople = Enumerable.Range(1, TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Select(sequence => TestDataPublicIds.For<Person>(TestDataScenarioPolicy.EmployeeNumber(sequence)))
            .ToArray();
        var secondPeople = Enumerable.Range(1, TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Select(sequence => TestDataPublicIds.For<Person>(TestDataScenarioPolicy.EmployeeNumber(sequence)))
            .ToArray();

        Assert.Equal(TestDataScenarioPolicy.ReusedDocumentedPersonCount, firstPeople.Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, firstPeople);
        Assert.Equal(firstPeople, secondPeople);

        Assert.Equal(
            TestDataPublicIds.For<OrganizationUnitPosition>("SUCURSAL_PR1_SUCURSAL1", "POS_CAJERO"),
            TestDataPublicIds.For<OrganizationUnitPosition>("SUCURSAL_PR1_SUCURSAL1", "POS_CAJERO"));
        Assert.Equal(
            TestDataPublicIds.For<PersonOrganizationalAssignment>("SATAXIS-TEST-0001", "AREA_SUCURSALES", "POS_LIDER_SUCURSALES"),
            TestDataPublicIds.For<PersonOrganizationalAssignment>("SATAXIS-TEST-0001", "AREA_SUCURSALES", "POS_LIDER_SUCURSALES"));
        Assert.Equal(
            TestDataPublicIds.For<PositionLaborRole>("POS_CAJERO", "RLAB_CAJERO"),
            TestDataPublicIds.For<PositionLaborRole>("POS_CAJERO", "RLAB_CAJERO"));
    }

    [Fact]
    public void NormalEntitiesKeepTheirRandomDefaultIdentifier()
    {
        var first = new Company();
        var second = new Company();

        Assert.NotEqual(Guid.Empty, first.PublicId);
        Assert.NotEqual(Guid.Empty, second.PublicId);
        Assert.NotEqual(first.PublicId, second.PublicId);
    }
}

using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationOrganizationalExclusionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionExclusionKeepsUnassignedPeopleAndRemovesAnyoneWithAnExcludedCurrentPosition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "EXCLUSION", Name = "Empresa incluida" };
        var otherCompany = new Company { Code = "OUTSIDE", Name = "Otra empresa" };
        var unitType = new OrganizationUnitType { Code = "EXCLUSION-UNIT", Name = "Tipo de unidad" };
        var cashier = new Position { Code = "CASHIER", Name = "Cajero" };
        var analyst = new Position { Code = "ANALYST", Name = "Analista" };
        db.AddRange(company, otherCompany, unitType, cashier, analyst);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "EXCLUSION", Name = "Unidad", OrganizationUnitTypeId = unitType.Id };
        var cashierPerson = Person("CASHIER", company.Id);
        var analystPerson = Person("ANALYST", company.Id);
        var unassignedPerson = Person("UNASSIGNED", company.Id);
        var multiplePositionsPerson = Person("MULTIPLE", company.Id);
        var outsidePerson = Person("OUTSIDE", otherCompany.Id);
        db.AddRange(unit, cashierPerson, analystPerson, unassignedPerson, multiplePositionsPerson, outsidePerson);
        await db.SaveChangesAsync();
        var cashierPair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = cashier.Id };
        var analystPair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = analyst.Id };
        db.AddRange(cashierPair, analystPair);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.AddRange(
            Assignment(cashierPerson.Id, cashierPair.Id, true),
            Assignment(analystPerson.Id, analystPair.Id, true),
            Assignment(multiplePositionsPerson.Id, cashierPair.Id, true),
            Assignment(multiplePositionsPerson.Id, analystPair.Id, false));
        await db.SaveChangesAsync();

        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var excluded = await resolver.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(false,
            [
                new("Company", [company.PublicId]),
                new("Position", [], [analyst.PublicId])
            ]), new CertificationTechnicalSelection(true)));
        Assert.Equal(new[] { cashierPerson.Id, unassignedPerson.Id }.Order(), excluded.PersonIds.Order());

        var included = await resolver.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(false,
            [
                new("Company", [company.PublicId]),
                new("Position", [cashier.PublicId])
            ]), new CertificationTechnicalSelection(true)));
        Assert.Equal(new[] { cashierPerson.Id, multiplePositionsPerson.Id }.Order(), included.PersonIds.Order());
    }

    private static Person Person(string code, long companyId) => new()
    {
        EmployeeNumber = code, FirstName = code, LastName = "Prueba", CompanyId = companyId,
        EmploymentStatus = "Active"
    };

    private static PersonOrganizationalAssignment Assignment(long personId, long positionId, bool primary) => new()
    {
        PersonId = personId, OrganizationUnitPositionId = positionId, IsPrimary = primary,
        ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
    };
}

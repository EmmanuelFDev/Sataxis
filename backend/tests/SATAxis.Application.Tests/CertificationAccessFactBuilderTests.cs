using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationAccessFactBuilderTests
{
    [Fact]
    public void RoleFactPreservesResolvedIdentityAndScope()
    {
        var person = new Person
        {
            Id = 11
        };
        var account = new Account
        {
            Id = 22,
            PersonId = person.Id,
            TechnicalPlatformId = 33
        };
        var role = new TechnicalRole
        {
            Id = 44,
            BusinessApplicationId = 55,
            Code = "ROLE-44",
            Name = "Rol técnico",
            Criticality = "Alta"
        };

        var fact = CertificationAccessFactBuilder.RoleFact(
            person,
            account,
            66,
            77,
            88,
            role,
            account.TechnicalPlatformId,
            null,
            null
        );

        Assert.Equal(person.Id, fact.PersonId);
        Assert.Equal(account.Id, fact.AccountId);
        Assert.Equal(account.TechnicalPlatformId, fact.TechnicalPlatformId);
        Assert.Equal(role.BusinessApplicationId, fact.BusinessApplicationId);
        Assert.Equal(role.Id, fact.AccessId);
        Assert.Equal(role.Code, fact.AccessCode);
        Assert.Equal(CertificationAccessKinds.TechnicalRole, fact.AccessKind);
        Assert.False(fact.IsOrphan);
        Assert.Empty(fact.ExpectedSources);
        Assert.Empty(fact.ObservedSources);
    }

    [Fact]
    public void ResolveAccountsUsesTheExactPersonApplicationConnectorRecipient()
    {
        var matchingAccount = new Account
        {
            Id = 10,
            TechnicalPlatformId = 100
        };
        var otherConnectorAccount = new Account
        {
            Id = 20,
            TechnicalPlatformId = 100
        };
        var platformOnlyAccount = new Account
        {
            Id = 30,
            TechnicalPlatformId = 100
        };
        var accountsById = new[]
        {
            matchingAccount,
            otherConnectorAccount,
            platformOnlyAccount
        }.ToDictionary(x => x.Id);
        var accountIdsByRecipientTarget = new Dictionary<(long, long, long), HashSet<long>>
        {
            [(1, 300, 400)] = new HashSet<long>
            {
                matchingAccount.Id
            },
            [(1, 300, 500)] = new HashSet<long>
            {
                otherConnectorAccount.Id
            }
        };

        var resolved = CertificationAccessFactBuilder.ResolveAccounts(
                accountsById,
                accountIdsByRecipientTarget,
                1,
                300,
                400
            )
            .ToList();

        var account = Assert.Single(resolved);
        Assert.Same(matchingAccount, account);
    }

    [Fact]
    public void ResolveAccountsDoesNotFallBackToAnotherConnectorOrThePlatform()
    {
        var account = new Account
        {
            Id = 10,
            TechnicalPlatformId = 100
        };
        var accountsById = new Dictionary<long, Account>
        {
            [account.Id] = account
        };
        var accountIdsByRecipientTarget = new Dictionary<(long, long, long), HashSet<long>>
        {
            [(1, 300, 500)] = new HashSet<long> { account.Id }
        };

        var resolved = CertificationAccessFactBuilder.ResolveAccounts(
                accountsById,
                accountIdsByRecipientTarget,
                1,
                300,
                400
            )
            .ToList();

        Assert.Null(Assert.Single(resolved));
    }

    [Fact]
    public void PermissionFactPreservesExpectedCandidateWhenRecipientAccountIsMissing()
    {
        var person = new Person { Id = 11 };
        var permission = new TechnicalPermission
        {
            Id = 44,
            BusinessApplicationId = 55,
            ConnectorId = 66,
            Code = "PERM-44",
            Name = "Permiso esperado",
            Criticality = "Medium"
        };
        var resolution = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Missing,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            Guid.NewGuid(),
            "APP",
            "Aplicación",
            Guid.NewGuid(),
            "CON",
            "Conector",
            0,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            BusinessApplicationConnectorInternalId: 77);

        var fact = CertificationAccessFactBuilder.PermissionFact(
            person,
            null,
            22,
            33,
            null,
            permission,
            new CertificationAccessSource(
                "DirectAssignment",
                1,
                "Asignación directa",
                "Asignación directa",
                "Acceso requerido",
                CertificationExpectedStates.Required),
            null,
            technicalPlatformId: 88,
            recipientResolution: resolution);

        Assert.Equal(person.Id, fact.PersonId);
        Assert.Null(fact.AccountId);
        Assert.Equal(88, fact.TechnicalPlatformId);
        Assert.False(fact.IsOrphan);
        Assert.Equal(CertificationEvaluationReasonCodes.MissingRecipientAccount, fact.EvaluationReasonCode);
        Assert.Same(resolution, fact.RecipientResolution);
        Assert.Single(fact.ExpectedSources);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpectedRoleTreePreservesMissingRecipientFactsInsideTechnicalScope(bool physical)
    {
        var person = new Person { Id = 11 };
        var role = new TechnicalRole
        {
            Id = 44,
            MaterializationMode = physical ? TechnicalRoleMaterializationModes.PlatformEntitlement : TechnicalRoleMaterializationModes.LogicalContainer,
            BusinessApplicationId = physical ? 55 : null,
            ConnectorId = physical ? 66 : null,
            Code = "ROLE-44",
            Name = "Rol técnico",
            Criticality = "Medium"
        };
        var permission = new TechnicalPermission
        {
            Id = 77,
            BusinessApplicationId = 55,
            ConnectorId = 66,
            Code = "PERM-77",
            Name = "Permiso heredado",
            Criticality = "Medium"
        };
        var resolution = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Missing,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            Guid.NewGuid(),
            "APP",
            "Aplicación",
            Guid.NewGuid(),
            "CON",
            "Conector",
            0,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            BusinessApplicationConnectorInternalId: 99);
        var facts = new List<CertificationAccessFact>();

        CertificationAccessFactBuilder.AddExpectedRoleTree(
            facts,
            person,
            new Dictionary<long, Account>(),
            new Dictionary<(long, long, long), HashSet<long>>(),
            22,
            33,
            34,
            role.Id,
            new CertificationAccessSource(
                "LaborRole",
                34,
                "RL-34",
                "Rol laboral",
                "Acceso requerido",
                CertificationExpectedStates.Required),
            new Dictionary<long, TechnicalRole> { [role.Id] = role },
            new Dictionary<long, TechnicalPermission> { [permission.Id] = permission },
            new Dictionary<long, long?> { [permission.ConnectorId] = 88 },
            new Dictionary<long, long[]> { [role.Id] = [role.Id] },
            new Dictionary<long, long[]> { [role.Id] = [permission.Id] },
            (_, _, _, _) => resolution);

        Assert.Equal(physical ? 2 : 1, facts.Count);
        if (!physical) Assert.Equal(CertificationAccessKinds.TechnicalPermission, Assert.Single(facts).AccessKind);
        Assert.All(facts, fact =>
        {
            Assert.Equal(person.Id, fact.PersonId);
            Assert.Null(fact.AccountId);
            Assert.Equal(88, fact.TechnicalPlatformId);
            Assert.False(fact.IsOrphan);
            Assert.Equal(CertificationEvaluationReasonCodes.MissingRecipientAccount, fact.EvaluationReasonCode);
            Assert.Same(resolution, fact.RecipientResolution);
            Assert.Single(fact.ExpectedSources);
        });
    }
}

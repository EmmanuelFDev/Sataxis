using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationAccessFactBuilder
{
    public static void AddExpectedRoleTree(
        ICollection<CertificationAccessFact> facts,
        Person person,
        IReadOnlyDictionary<long, Account> accountsById,
        IReadOnlyDictionary<(long PersonId, long BusinessApplicationId, long ConnectorId), HashSet<long>> accountIdsByRecipientTarget,
        long? organizationUnitId,
        long? positionId,
        long? laborRoleId,
        long rootRoleId,
        CertificationAccessSource source,
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, TechnicalPermission> permissions,
        IReadOnlyDictionary<long, long?> connectorPlatformIds,
        IReadOnlyDictionary<long, long[]> roleClosureMap,
        IReadOnlyDictionary<long, long[]> rolePermissionMap,
        Func<Person, Account?, long, long, CertificationRecipientResolutionSnapshot> resolveRecipient
    )
    {
        var roleIds = roleClosureMap.GetValueOrDefault(rootRoleId) ?? new[]
        {
            rootRoleId
        };

        foreach (var technicalRoleId in roleIds)
        {
            if (!roles.TryGetValue(
                    technicalRoleId,
                    out var role
                ))
            {
                continue;
            }

            var effectiveSource = technicalRoleId == rootRoleId
                ? source
                : source with
                {
                    Reason = $"{source.Reason} Incluye el subrol técnico {role.Code}."
                };
            if (role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
            {
                var applicationId = role.BusinessApplicationId
                    ?? throw new InvalidOperationException($"El Rol Técnico físico {role.Code} no tiene Aplicación.");
                var connectorId = role.ConnectorId
                    ?? throw new InvalidOperationException($"El Rol Técnico físico {role.Code} no tiene Conector.");
                var technicalPlatformId = connectorPlatformIds.GetValueOrDefault(connectorId);

                foreach (var account in ResolveAccounts(
                         accountsById,
                         accountIdsByRecipientTarget,
                         person.Id,
                         applicationId,
                         connectorId
                     ))
                {
                    facts.Add(
                        RoleFact(
                            person,
                            account,
                            organizationUnitId,
                            positionId,
                            laborRoleId,
                            role,
                            technicalPlatformId,
                            effectiveSource,
                            null,
                            resolveRecipient(person, account, applicationId, connectorId)
                        )
                    );
                }
            }

            if (!rolePermissionMap.TryGetValue(
                    role.Id,
                    out var permissionIds
                ))
            {
                continue;
            }

            foreach (var technicalPermissionId in permissionIds)
            {
                if (!permissions.TryGetValue(
                        technicalPermissionId,
                        out var permission
                    ))
                {
                    continue;
                }

                foreach (var account in ResolveAccounts(
                             accountsById,
                             accountIdsByRecipientTarget,
                             person.Id,
                             permission.BusinessApplicationId,
                             permission.ConnectorId
                         ))
                {
                    facts.Add(
                        PermissionFact(
                            person,
                            account,
                            organizationUnitId,
                            positionId,
                            laborRoleId,
                            permission,
                            effectiveSource with
                            {
                                Reason = $"Permiso heredado del rol técnico {role.Code}. {source.Reason}"
                            },
                            null,
                            connectorPlatformIds.GetValueOrDefault(permission.ConnectorId),
                            resolveRecipient(person, account, permission.BusinessApplicationId, permission.ConnectorId)
                        )
                    );
                }
            }
        }
    }

    public static IEnumerable<Account?> ResolveAccounts(
        IReadOnlyDictionary<long, Account> accountsById,
        IReadOnlyDictionary<(long PersonId, long BusinessApplicationId, long ConnectorId), HashSet<long>> accountIdsByRecipientTarget,
        long personId,
        long businessApplicationId,
        long connectorId
    )
    {
        if (!accountIdsByRecipientTarget.TryGetValue(
                (personId, businessApplicationId, connectorId),
                out var accountIds
            )
            || accountIds.Count != 1)
        {
            return new Account?[]
            {
                null
            };
        }

        var accountId = accountIds.Single();
        if (!accountsById.TryGetValue(accountId, out var account))
        {
            return new Account?[]
            {
                null
            };
        }

        return new Account?[]
        {
            account
        };
    }

    public static CertificationAccessFact RoleFact(
        Person? person,
        Account? account,
        long? organizationUnitId,
        long? positionId,
        long? laborRoleId,
        TechnicalRole role,
        long? technicalPlatformId,
        CertificationAccessSource? expected,
        CertificationObservedSource? observed,
        CertificationRecipientResolutionSnapshot? recipientResolution = null
    )
    {
        return new CertificationAccessFact(
            person?.Id,
            account?.Id,
            organizationUnitId,
            positionId,
            laborRoleId,
            technicalPlatformId,
            role.BusinessApplicationId,
            CertificationAccessKinds.TechnicalRole,
            role.Id == 0 ? null : role.Id,
            role.Code,
            role.Name,
            role.Criticality,
            person is null || account is not null && account.PersonId is null,
            expected is null
                ? Array.Empty<CertificationAccessSource>()
                : new[]
                {
                    expected
                },
            observed is null
                ? Array.Empty<CertificationObservedSource>()
                : new[]
                {
                    observed
                },
            EvaluationReasonCode: recipientResolution?.ReasonCode ?? string.Empty,
            RecipientResolution: recipientResolution
        );
    }

    public static CertificationAccessFact PermissionFact(
        Person? person,
        Account? account,
        long? organizationUnitId,
        long? positionId,
        long? laborRoleId,
        TechnicalPermission permission,
        CertificationAccessSource? expected,
        CertificationObservedSource? observed,
        long? technicalPlatformId = null,
        CertificationRecipientResolutionSnapshot? recipientResolution = null
    )
    {
        return new CertificationAccessFact(
            person?.Id,
            account?.Id,
            organizationUnitId,
            positionId,
            laborRoleId,
            technicalPlatformId ?? account?.TechnicalPlatformId,
            permission.BusinessApplicationId,
            CertificationAccessKinds.TechnicalPermission,
            permission.Id == 0 ? null : permission.Id,
            permission.Code,
            permission.Name,
            permission.Criticality,
            person is null || account is not null && account.PersonId is null,
            expected is null
                ? Array.Empty<CertificationAccessSource>()
                : new[]
                {
                    expected
                },
            observed is null
                ? Array.Empty<CertificationObservedSource>()
                : new[]
                {
                    observed
                },
            EvaluationReasonCode: recipientResolution?.ReasonCode ?? string.Empty,
            RecipientResolution: recipientResolution
        );
    }
}

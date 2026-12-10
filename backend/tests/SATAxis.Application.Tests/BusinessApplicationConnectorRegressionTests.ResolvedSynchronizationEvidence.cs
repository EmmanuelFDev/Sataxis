using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task SynchronizationEvidenceKeepsTheGroupResolvedDuringItsQuerySql(bool roleTarget, bool present)
    {
        // SQL real para persistencia, autoridad y revocaciones gobernadas; identidad LDAP sintética.
        // No se leen credenciales ni se envían operaciones a AD.
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var fixtureContext = fixture.CreateContext();
        var executable = ResolveExternalProcessAdapterPath();
        var command = JsonSerializer.Serialize(new
        {
            executable, arguments = new[] { "query-present" },
            workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 }
        });
        var (db, definition) = await CreateExternalResolutionTestContextAsync(
            TechnicalConnectionTypes.CommandLine, "CommandLine", command,
            fixtureContext.Database.GetConnectionString());
        await using (db)
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            connector.ReadOnlyMode = false;
            connector.SupportsRemediation = true;
            var person = new Person { EmployeeNumber = "EVIDENCIA", FirstName = "Persona", LastName = "Prueba" };
            var resource = new TechnicalAccessResource
            {
                Code = "GRUPO", TechnicalConnectionId = connector.TechnicalConnectionId,
                BusinessApplicationId = definition.BusinessApplicationId,
                ExternalReference = "GrupoPrueba", ExternalReferenceType = "SamAccountName"
            };
            db.AddRange(person, resource, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await db.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, Username = "cuenta-prueba",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(account);
            await db.SaveChangesAsync();
            var identity = new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ExternalAccountId = "S-1-5-21-1-2-3-1001", ExternalAccountIdType = "SID", ExternalScope = "dominio-prueba"
            };
            TechnicalRole? role = roleTarget ? new TechnicalRole
            {
                Code = "ROL-EVIDENCIA", Name = "Rol de prueba", BusinessApplicationId = definition.BusinessApplicationId,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement
            } : null;
            TechnicalPermission? permission = roleTarget ? null : new TechnicalPermission
            {
                Code = "PERMISO-EVIDENCIA", Name = "Permiso de prueba", BusinessApplicationId = definition.BusinessApplicationId,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
            };
            db.Add(identity);
            if (role is not null) db.Add(role);
            if (permission is not null) db.Add(permission);
            await db.SaveChangesAsync();
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
            {
                db.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = operation,
                    ExecutionMode = "Automatic", CommandTemplate = command, IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
                if (role is not null)
                    db.Add(new TechnicalRoleOperation { TechnicalRoleId = role.Id, OperationType = operation,
                        ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited });
                else
                    db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission!.Id, OperationType = operation,
                        ExecutionMode = "InheritConnector" });
            }
            await db.SaveChangesAsync();
            var audit = new IdentityTestAuditWriter();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit, new ExecutionQueueService(db));
            var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db), null!, recipients);
            await impact.ReconcilePersonAccessByInternalIdAsync(person.Id, new AccessImpactRequest(
                Reason: "Comprobar la evidencia resuelta", SynchronizePhysicalState: true,
                SynchronizationSelection: new(AccountAccessSynchronizationSelection.ConnectorApplications, [account.PublicId])));
            var query = await db.AccessRemediationTasks.SingleAsync(x =>
                x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization");
            query.Status = AccessRemediationStatuses.Running;
            await db.SaveChangesAsync();
            var payload = new Dictionary<string, string>
            {
                ["externalAccountId"] = identity.ExternalAccountId,
                ["externalAccountIdType"] = identity.ExternalAccountIdType,
                ["externalAccountScope"] = identity.ExternalScope,
                ["resourceExternalReference"] = resource.ExternalReference,
                ["resourceExternalReferenceType"] = resource.ExternalReferenceType,
                ["resourceExternalScope"] = resource.ExternalScope ?? "",
                ["resourcePath"] = resource.ResourcePath ?? "",
                ["resolvedResourceExternalReference"] = resource.ResolvedExternalReference,
                ["resolvedResourceExternalReferenceType"] = resource.ResolvedExternalReferenceType,
                ["resolvedResourcePath"] = resource.ResolvedResourcePath ?? ""
            };
            Assert.Empty(payload["resolvedResourceExternalReference"]);
            const string groupSid = "S-1-5-21-1-2-3-2001";
            const string groupDn = "CN=GrupoPrueba,DC=prueba,DC=invalid";
            await TechnicalAccessResourceIdentityPersistence.PersistAsync(db, resource, groupSid, "SID", groupDn);
            AccessImpactService.SetActiveDirectoryGroupPayload(payload, groupSid,
                "cbad0000-0000-0000-0000-000000000001", groupDn, "GrupoPrueba");
            var result = AccessImpactService.PlatformExecutionResult.Success("Consulta AD de prueba", JsonSerializer.Serialize(new
            {
                accountSid = identity.ExternalAccountId, groupSid, groupDn,
                isDirectMember = present, isPrimaryGroup = false, isNestedMember = false
            })) with { Executed = false, ObservationPerformed = true };
            var writer = typeof(AccessImpactService).GetMethod("WritePlatformEvidenceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)writer.Invoke(impact, [person, account, role, permission, connector, null,
                "Query", payload, "", result, query.Id, CancellationToken.None, null])!;
            var observation = await SynchronizationAccessEvidence.ReadAsync(db, query, role?.Id, permission?.Id,
                CancellationToken.None, allowRunningQuery: true);
            Assert.True(observation.Valid, observation.Error);
            Assert.Equal(present, observation.Present);
            Assert.Equal(present ? 1 : 0, await recipients.CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(query.Id));
            query = await db.AccessRemediationTasks.SingleAsync(x => x.Id == query.Id);
            query.Status = AccessRemediationStatuses.Verified;
            await db.SaveChangesAsync();
            var evidence = await db.PlatformAccessChangeEvidence.SingleAsync(x => x.AccessRemediationTaskId == query.Id);
            using (var request = JsonDocument.Parse(evidence.RequestJson))
            {
                var observedResource = request.RootElement.GetProperty("technicalAccessResource");
                Assert.Equal("GrupoPrueba", observedResource.GetProperty("externalReference").GetString());
                Assert.Equal(groupSid, observedResource.GetProperty("resolvedExternalReference").GetString());
                Assert.Equal(groupDn, observedResource.GetProperty("resolvedResourcePath").GetString());
            }
            if (present)
            {
                var revoke = await db.AccessRemediationTasks.SingleAsync(x => x.RemediationType == "GovernedPermissionRevoke"
                    || x.RemediationType == "GovernedRoleRevoke");
                Assert.True(await ObservedAccessRevocationAuthority.IsValidAsync(db, revoke, CancellationToken.None));
                Assert.Null(revoke.CertificationItemId);
                Assert.Null(revoke.ApplicationConnectorAccountRecipientId);
            }

            // Otra conexión cambia un único campo tras la consulta. La evidencia anterior nunca autoriza el destino nuevo.
            var changes = new (Action<TechnicalAccessResource> Apply, string Error)[]
            {
                (x => x.ExternalReference = "OtroGrupo", "definición"),
                (x => x.ExternalReferenceType = "OtraReferencia", "definición"),
                (x => x.ExternalScope = "otro-ámbito", "ámbito"),
                (x => x.ResourcePath = "otra-ruta", "definición"),
                (x => x.ResolvedExternalReference = "S-1-5-21-1-2-3-9999", "identidad física"),
                (x => x.ResolvedExternalReferenceType = "ObjectGuid", "identidad física"),
                (x => x.ResolvedResourcePath = "CN=OtroGrupo,DC=prueba,DC=invalid", "identidad física")
            };
            foreach (var change in changes)
            {
                await using var concurrent = fixture.CreateContext();
                var changed = await concurrent.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id);
                var before = concurrent.Entry(changed).CurrentValues.Clone();
                change.Apply(changed);
                await concurrent.SaveChangesAsync();
                observation = await SynchronizationAccessEvidence.ReadAsync(db, query, role?.Id, permission?.Id, CancellationToken.None);
                Assert.False(observation.Valid);
                Assert.Contains(change.Error, observation.Error);
                var version = changed.RowVersion;
                concurrent.Entry(changed).CurrentValues.SetValues(before);
                changed.RowVersion = version;
                await concurrent.SaveChangesAsync();
            }
            observation = await SynchronizationAccessEvidence.ReadAsync(db, query, role?.Id, permission?.Id, CancellationToken.None);
            Assert.True(observation.Valid, observation.Error);
            var originalResult = evidence.ResultJson;
            foreach (var invalidResult in new (string Json, string Error)[]
            {
                ("{}", "incompleta"),
                ("{\"Executed\":false}", "ejecutada y verificada"),
                (JsonSerializer.Serialize(new { Executed = true, StructuredOutputJson = "{}" }), "estado de acceso"),
                (JsonSerializer.Serialize(new { Executed = true,
                    StructuredOutputJson = "{\"permissionPresent\":true,\"isInherited\":true}" }), "heredado")
            })
            {
                evidence.ResultJson = invalidResult.Json;
                await db.SaveChangesAsync();
                observation = await SynchronizationAccessEvidence.ReadAsync(db, query, role?.Id, permission?.Id, CancellationToken.None);
                Assert.False(observation.Valid);
                Assert.Contains(invalidResult.Error, observation.Error);
            }
            evidence.ResultJson = originalResult;
            await db.SaveChangesAsync();
            Assert.Empty(await db.CertificationItems.ToArrayAsync());
            Assert.Empty(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
        }
    }
}

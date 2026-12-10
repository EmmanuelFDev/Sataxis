using System.Text.Json;
using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationEvaluationEngineTests
{
    private readonly CertificationEvaluationEngine _engine = new();
    private static Guid PublicId(int value)
    {
        return Guid.Parse($"00000000-0000-0000-0000-{value:D12}");
    }

    [Fact]
    public void EvaluationVersionUsesSemanticCertificationNameInsteadOfLegacyStageNumber()
    {
        Assert.StartsWith("certification-evaluation-v", CertificationEvaluationVersions.Current, StringComparison.Ordinal);
        Assert.DoesNotMatch("^[0-9]+\\.[0-9]+$", CertificationEvaluationVersions.Current);
        Assert.Equal("certification-evaluation-v2", CertificationEvaluationVersions.Current);
    }

    [Fact]
    public void EvaluatesExpectedAndObservedAccessTransparently()
    {
        var facts = new[]
        {
            Fact(1, 11, 101, "ROLE-OK", expected: Required("Position", "Analista", "Requerido por posición"), observed: Observed("ADGroup", "GG_ROLE_OK")),
            Fact(2, 12, 102, "PERM-MISSING", expected: Required("TechnicalRole", "Aprobador", "Requerido por Rol Técnico")),
            Fact(3, 13, 103, "PERM-EXCESS", observed: Observed("SqlConnector", "PERM-EXCESS")),
            Fact(4, 14, 104, "ROLE-FORBIDDEN", expected: Forbidden("SecurityMatrix", "Matriz SoD", "Acceso prohibido"), observed: Observed("SapConnector", "ROLE-FORBIDDEN")),
            Fact(null, 15, 105, "ORPHAN-ADMIN", observed: Observed("ADGroup", "GG_ORPHAN_ADMIN"), orphan: true, critical: true)
        };

        var result = _engine.Evaluate(facts, CertificationScope.All);

        Assert.Equal(5, result.Count);
        Assert.Equal(CertificationAccessComparisonResults.Compliant, ResultFor(result, "ROLE-OK").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Missing, ResultFor(result, "PERM-MISSING").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Excess, ResultFor(result, "PERM-EXCESS").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Forbidden, ResultFor(result, "ROLE-FORBIDDEN").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Orphan, ResultFor(result, "ORPHAN-ADMIN").AccessComparisonResult);

        Assert.Contains("posición", ResultFor(result, "ROLE-OK").EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("plataforma", ResultFor(result, "PERM-MISSING").EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no está autorizado", ResultFor(result, "PERM-EXCESS").EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Revoke", ResultFor(result, "ROLE-FORBIDDEN").Recommendation);
        Assert.Equal("DisableAccount", ResultFor(result, "ORPHAN-ADMIN").Recommendation);
    }

    [Fact]
    public void MergesPositionTechnicalRoleDirectPolicyAndConnectorEvidence()
    {
        var canonical = Fact(9, 90, 909, "PAY-APPROVE",
            expected: Required("Position", "Tesorería", "Requerido por posición"),
            observed: Observed("ADGroup", "GG_PAY_APPROVE"));
        var sameAccess = canonical with
        {
            ExpectedSources = new[]
            {
                Required("TechnicalRole", "Aprobador de pagos", "Requerido por Rol Técnico"),
                Required("DirectAssignment", "Excepción aprobada", "Asignación directa vigente")
            },
            ObservedSources = new[]
            {
                Observed("SqlConnector", "PAY-APPROVE")
            }
        };

        var evaluation = Assert.Single(_engine.Evaluate(new[] { canonical, sameAccess }, CertificationScope.All));
        Assert.Equal(CertificationAccessComparisonResults.Compliant, evaluation.AccessComparisonResult);
        Assert.Equal(3, evaluation.ExpectedSources.Count);
        Assert.Equal(2, evaluation.ObservedSources.Count);
        Assert.Contains("Aprobador de pagos", evaluation.EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GG_PAY_APPROVE", evaluation.EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null, 15, true, true, 1)]
    [InlineData(null, 16, true, true, 0)]
    [InlineData(2L, 15, true, true, 0)]
    [InlineData(null, 15, false, true, 0)]
    [InlineData(null, 15, true, false, 0)]
    public void FrozenPeopleKeepOnlyAuthorizedUnownedAccounts(long? personId, long accountId,
        bool orphan, bool includeOrphans, int expectedCount)
    {
        var scope = CertificationScope.All with
        {
            PersonIds = new HashSet<long> { 1 }, AccountIds = new HashSet<long> { 15 }, IncludeOrphans = includeOrphans
        };
        var fact = Fact(personId, accountId, 105, "HUERFANA", observed: Observed("PlatformAccount", "cuenta"), orphan: orphan);
        var result = _engine.Evaluate([fact], scope);
        Assert.Equal(expectedCount, result.Count);
        if (expectedCount > 0) Assert.Equal(CertificationAccessComparisonResults.Orphan, result[0].AccessComparisonResult);
    }

    [Fact]
    public void MergesRoleResolutionWithoutMultiplyingTheCertifiableTarget()
    {
        var target = new CertificationFulfillmentTargetSnapshot(
            CertificationAccessKinds.TechnicalRole,
            50,
            "AD-PADRE",
            "Grupo Padre",
            new CertificationQueryOperationSnapshot("Query", 5, "AD", "Active Directory", "Automatic", "Connector", "RoleOnly", 60, 1, "Executor", "hash"));
        var capability = new CertificationEffectiveCapabilitySnapshot(
            70,
            "CAP-LECTURA",
            "Lectura",
            "Medium",
            [[new CertificationTechnicalRolePathStep(50, "AD-PADRE", "Grupo Padre", null)]]);
        var resolution = new CertificationTechnicalRoleResolutionSnapshot(
            50,
            "AD-PADRE",
            "Grupo Padre",
            "Query",
            "resolution-hash",
            CertificationAccessKinds.TechnicalRole,
            50,
            [[new CertificationTechnicalRolePathStep(50, "AD-PADRE", "Grupo Padre", null)]],
            Array.Empty<CertificationTechnicalRoleOperationSnapshot>(),
            Array.Empty<string>());
        var expected = Fact(1, 11, 101, "AD-PADRE", expected: Required("TechnicalRole", "Grupo Padre", "Requerido")) with
        {
            AccessKind = CertificationAccessKinds.TechnicalRole,
            AccessId = 50,
            FulfillmentTarget = target,
            EffectiveCapabilities = [capability],
            TechnicalRoleResolutions = [resolution]
        };
        var observed = expected with
        {
            ExpectedSources = Array.Empty<CertificationAccessSource>(),
            ObservedSources = [Observed("ADGroup", "AD-PADRE")]
        };

        var evaluation = Assert.Single(_engine.Evaluate([expected, observed], CertificationScope.All));

        Assert.Equal(CertificationAccessComparisonResults.Compliant, evaluation.AccessComparisonResult);
        Assert.Equal(CertificationAccessKinds.TechnicalRole, evaluation.AccessKind);
        Assert.Equal("AD-PADRE", evaluation.FulfillmentTarget?.Code);
        Assert.Equal("CAP-LECTURA", Assert.Single(evaluation.EffectiveCapabilities!).Code);
        Assert.Equal("resolution-hash", Assert.Single(evaluation.TechnicalRoleResolutions!).ResolutionFingerprint);
    }

    [Fact]
    public void ScopeFiltersPeopleApplicationsAndResults()
    {
        var scope = CertificationScope.Parse("""
            {
              "personIds": [1],
              "businessApplicationIds": [101],
              "includeCompliant": false,
              "includeMissing": true,
              "includeExcess": false,
              "includeOrphans": false
            }
            """);

        var facts = new[]
        {
            Fact(1, 11, 101, "MISSING", expected: Required("Position", "Puesto", "Requerido")),
            Fact(1, 11, 101, "OK", expected: Required("Position", "Puesto", "Requerido"), observed: Observed("AD", "OK")),
            Fact(2, 12, 101, "OTHER-PERSON", expected: Required("Position", "Puesto", "Requerido")),
            Fact(1, 13, 999, "OTHER-APP", expected: Required("Position", "Puesto", "Requerido"))
        };

        var evaluation = Assert.Single(_engine.Evaluate(facts, scope));
        Assert.Equal("MISSING", evaluation.AccessCode);
        Assert.Equal(CertificationAccessComparisonResults.Missing, evaluation.AccessComparisonResult);
    }

    [Fact]
    public void CanonicalScopeDoesNotExposeAccessKindsOutsideTheTechnicalBoundary()
    {
        var scope = CertificationScope.All with
        {
            AccessKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                CertificationAccessKinds.TechnicalPermission
            }
        };
        var permission = Fact(1, 11, 101, "PERMISSION", observed: Observed("AD", "PERMISSION"));
        var role = Fact(1, 11, 101, "ROLE", observed: Observed("AD", "ROLE")) with
        {
            AccessKind = CertificationAccessKinds.TechnicalRole
        };

        var evaluation = Assert.Single(_engine.Evaluate(new[] { permission, role }, scope));

        Assert.Equal("PERMISSION", evaluation.AccessCode);
    }

    [Fact]
    public void RoleOnlyScopeDoesNotTreatAnEmptyPermissionSetAsUnrestricted()
    {
        var scope = CertificationScope.All with
        {
            AccessKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                CertificationAccessKinds.TechnicalRole
            },
            RoleIds = new HashSet<long> { 55 },
            PermissionIds = new HashSet<long>()
        };
        var role = Fact(1, 11, 101, "ROLE-ONLY", observed: Observed("AD", "ROLE-ONLY")) with
        {
            AccessKind = CertificationAccessKinds.TechnicalRole,
            AccessId = 55
        };
        var unrelatedPermission = Fact(1, 11, 101, "UNRELATED-PERMISSION", observed: Observed("AD", "UNRELATED-PERMISSION"));

        var evaluation = Assert.Single(_engine.Evaluate([role, unrelatedPermission], scope));

        Assert.Equal("ROLE-ONLY", evaluation.AccessCode);
    }

    [Fact]
    public void ScopeUsesOnlyCanonicalTechnicalPlatformAndBusinessApplicationNames()
    {
        var canonical = CertificationScope.Parse("""
            {
              "technicalPlatformIds": [7],
              "businessApplicationIds": [8]
            }
            """);
        var obsolete = CertificationScope.Parse("""
            {
              "systemIds": [7],
              "applicationIds": [8]
            }
            """);

        Assert.Contains(7, canonical.TechnicalPlatformIds);
        Assert.Contains(8, canonical.BusinessApplicationIds);
        Assert.Empty(obsolete.TechnicalPlatformIds);
        Assert.Empty(obsolete.BusinessApplicationIds);
    }

    [Fact]
    public void ExpectedAccessWithoutPlatformEvidenceIsNotEvaluable()
    {
        var fact = Fact(
            7,
            70,
            707,
            "PERM-SIN-EVIDENCIA",
            expected: Required("Position", "Cajero", "Requerido por posición"),
            evidenceAvailable: false) with
        {
            EvidenceFailureExplanation = "La captura del Conector AD no acreditó la ausencia para la Cuenta ana."
        };

        var evaluation = Assert.Single(_engine.Evaluate(new[] { fact }, CertificationScope.All));

        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, evaluation.AccessComparisonResult);
        Assert.False(evaluation.EvidenceAvailable);
        Assert.Equal("WaitForEvidence", evaluation.Recommendation);
        Assert.Contains("no pudo evaluarse", evaluation.EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Conector AD", evaluation.EvaluationExplanation);
        Assert.DoesNotContain("no se encontró en la evidencia", evaluation.EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingRecipientIsNotEvaluableEvenWhenSourceEvidenceIsAvailable()
    {
        var resolution = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Missing,
            CertificationEvaluationReasonCodes.MissingRecipientAccount,
            PublicId(101),
            "APP",
            "Aplicación",
            PublicId(202),
            "CON",
            "Conector exacto",
            0,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            BusinessApplicationConnectorInternalId: 303);
        var fact = Fact(
            7,
            null,
            707,
            "PERM-SIN-RECEPTOR",
            expected: Required("DirectAssignment", "Asignación directa", "Acceso requerido")) with
        {
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount,
            RecipientResolution = resolution
        };

        var accountScopedCampaign = CertificationScope.All with
        {
            AccountIds = new HashSet<long> { 70 }
        };
        var evaluation = Assert.Single(_engine.Evaluate(new[] { fact }, accountScopedCampaign));

        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, evaluation.AccessComparisonResult);
        Assert.True(evaluation.EvidenceAvailable);
        Assert.Equal("ResolveRecipientAccount", evaluation.Recommendation);
        Assert.Equal(CertificationEvaluationReasonCodes.MissingRecipientAccount, evaluation.EvaluationReasonCode);
        Assert.Contains("Conector exacto", evaluation.EvaluationExplanation, StringComparison.Ordinal);
        Assert.Null(evaluation.AccountId);
    }

    [Fact]
    public void ObservedAccessWithoutExpectedSourceOrRecipientIsExcess()
    {
        var resolution = new CertificationRecipientResolutionSnapshot("Missing", "MissingRecipientAccount", PublicId(101), "APP", "Aplicación",
            PublicId(202), "CON", "Conector exacto", 0, null, "", "", "", "", "");
        var fact = Fact(7, 70, 707, "OBSERVADO-SIN-AUTORIDAD",
            observed: Observed("Connector", "Lectura real disponible")) with
        {
            RecipientResolution = resolution,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount
        };
        var result = Assert.Single(_engine.Evaluate(new[] { fact }, CertificationScope.All));

        Assert.Equal(CertificationAccessComparisonResults.Excess, result.AccessComparisonResult);
        Assert.Equal("RevokeOrJustify", result.Recommendation);
        Assert.True(result.Observed);
        Assert.False(result.Expected);
    }

    [Fact]
    public void ObservedAccessWithoutVerifiedExternalIdentityIsNotEvaluable()
    {
        var fact = Fact(7, 70, 707, "OBSERVADO-SIN-IDENTIDAD",
            observed: Observed("Connector", "Lectura real disponible")) with
        {
            ObservedIdentityVerified = false
        };

        var result = Assert.Single(_engine.Evaluate(new[] { fact }, CertificationScope.All));

        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, result.AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.UnverifiedExternalIdentity, result.EvaluationReasonCode);
        Assert.Equal("ResolveExternalIdentity", result.Recommendation);
    }

    [Theory]
    [InlineData(true, CertificationAccessComparisonResults.Forbidden)]
    [InlineData(false, CertificationAccessComparisonResults.NotApplicable)]
    public void ForbiddenAccessDoesNotNeedARecipientWhenEvidenceIsComplete(bool observed, string expectedResult)
    {
        var resolution = new CertificationRecipientResolutionSnapshot("Missing", "MissingRecipientAccount",
            PublicId(101), "APP", "Aplicación", PublicId(202), "CON", "Conector exacto",
            0, null, "", "", "", "", "");
        var fact = Fact(7, 70, 707, "PROHIBIDO-SIN-RECEPTOR",
            expected: Forbidden("SecurityMatrix", "Matriz SoD", "Acceso prohibido"),
            observed: observed ? Observed("Connector", "Lectura real disponible") : null) with
        {
            RecipientResolution = resolution
        };

        var results = _engine.Evaluate([fact], CertificationScope.All);
        if (expectedResult == CertificationAccessComparisonResults.NotApplicable)
            Assert.Empty(results);
        else
            Assert.Equal(expectedResult, Assert.Single(results).AccessComparisonResult);
    }

    [Fact]
    public void ObservedAccessWithUnresolvedExpectedAccountRemainsNotEvaluable()
    {
        var resolution = new CertificationRecipientResolutionSnapshot("Missing", "MissingRecipientAccount", PublicId(101), "APP", "Aplicación",
            PublicId(202), "CON", "Conector exacto", 0, null, "", "", "", "", "");
        var expected = Fact(7, null, 707, "PERMISO", expected: Required("DirectAssignment", "Asignación directa", "Acceso requerido")) with
        {
            RecipientResolution = resolution,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount
        };
        var observed = Fact(7, 70, 707, "PERMISO", observed: Observed("Connector", "Lectura real disponible")) with
        {
            RecipientResolution = resolution,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount
        };

        var results = _engine.Evaluate(new[] { expected, observed }, CertificationScope.All);

        Assert.Equal(2, results.Count);
        Assert.All(results, result => Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, result.AccessComparisonResult));
    }

    [Fact]
    public void ExpectedInOneAccountAndObservedInAnotherRemainTwoFindings()
    {
        var expected = Fact(7, 70, 707, "PERMISO",
            expected: Required("DirectAssignment", "Asignación directa", "Acceso requerido"));
        var observed = Fact(7, 71, 707, "PERMISO",
            observed: Observed("Connector", "Lectura real disponible"));

        var results = _engine.Evaluate([expected, observed], CertificationScope.All);

        Assert.Equal(2, results.Count);
        Assert.Equal(CertificationAccessComparisonResults.Missing,
            Assert.Single(results.Where(x => x.AccountId == 70)).AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Excess,
            Assert.Single(results.Where(x => x.AccountId == 71)).AccessComparisonResult);
    }

    [Fact]
    public void ObservedAccessWithAmbiguousRecipientRemainsNotEvaluable()
    {
        var resolution = new CertificationRecipientResolutionSnapshot("Ambiguous", "AmbiguousRecipientAccount", PublicId(101), "APP", "Aplicación",
            PublicId(202), "CON", "Conector exacto", 2, null, "", "", "", "", "");
        var observed = Fact(7, 70, 707, "PERMISO", observed: Observed("Connector", "Lectura real disponible")) with
        {
            RecipientResolution = resolution,
            EvaluationReasonCode = CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
        };

        var result = Assert.Single(_engine.Evaluate(new[] { observed }, CertificationScope.All));

        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, result.AccessComparisonResult);
        Assert.Equal("ResolveRecipientAccount", result.Recommendation);
    }

    [Theory]
    [InlineData("FormalPositionRole", "posición y rol laboral")]
    [InlineData("FormalContextualRole", "rol laboral contextual")]
    [InlineData("FormalAdditionalRole", "rol laboral adicional")]
    [InlineData("PersonAgileRoleAssignment", "asignación de Rol Agile")]
    [InlineData("AuthorizedException", "excepción autorizada")]
    [InlineData("ObservedRoleAssignment", "asignación de rol observada")]
    [InlineData("ObservedPermissionAssignment", "asignación de permiso observada")]
    [InlineData("DirectAssignment", "asignación directa")]
    [InlineData("PlatformConnector", "conector de plataforma")]
    [InlineData("PlatformAccount", "cuenta de plataforma")]
    [InlineData("LaborRole", "rol laboral")]
    [InlineData("AgileRole", "rol Agile")]
    [InlineData("InternalSourceWithoutTranslation", "origen registrado")]
    public void EvaluationExplanationUsesSpanishSourceLabels(
        string sourceType,
        string expectedLabel
    )
    {
        var fact = Fact(7, 70, 707, $"PERM-{sourceType}", expected: Required(sourceType, "Origen", "Motivo"));

        var evaluation = Assert.Single(_engine.Evaluate(new[] { fact }, CertificationScope.All));

        Assert.Contains($"{expectedLabel}: Origen", evaluation.EvaluationExplanation, StringComparison.Ordinal);
        Assert.DoesNotContain($"{sourceType}: Origen", evaluation.EvaluationExplanation, StringComparison.Ordinal);
    }

    [Fact]
    public void ScopeDimensionParserReadsPublicIdsCreatedByTheCampaignWizard()
    {
        var dimensions = CertificationScope.ParseDimensions($$"""
            {
              "dimensions": [
                { "type": "Position", "ids": ["{{PublicId(15)}}"], "includeDescendants": true },
                { "type": "BusinessApplication", "ids": ["{{PublicId(2)}}"] }
              ]
            }
            """);

        Assert.Equal(new[] { "Position", "Application" }, dimensions.Select(x => x.Type));
        Assert.Equal(new[] { PublicId(15) }, dimensions[0].Ids);
        Assert.Equal(new[] { PublicId(2) }, dimensions[1].Ids);
    }

    [Theory]
    [InlineData("OrganizationUnit", "OrganizationUnit")]
    [InlineData("CostCenter", "CostCenter")]
    [InlineData("Position", "Position")]
    [InlineData("LaborRole", "LaborRole")]
    [InlineData("Person", "Person")]
    [InlineData("Account", "Account")]
    [InlineData("TechnicalPlatform", "TechnicalPlatform")]
    [InlineData("Application", "Application")]
    [InlineData("Role", "TechnicalRole")]
    [InlineData("Permission", "TechnicalPermission")]
    [InlineData("CriticalPermissions", "CriticalPermissions")]
    [InlineData("Tribe", "Tribe")]
    [InlineData("Squad", "Squad")]
    [InlineData("Chapter", "Chapter")]
    [InlineData("Guild", "Guild")]
    [InlineData("AgileRole", "AgileRole")]
    public void ScopeDimensionParserRecognizesEveryWizardDimension(
        string wizardType,
        string canonicalType
    )
    {
        var dimensions = CertificationScope.ParseDimensions($$"""
            {
              "dimensions": [
                { "type": "{{wizardType}}", "ids": ["{{PublicId(7)}}"], "includeDescendants": false }
              ]
            }
            """);

        var dimension = Assert.Single(dimensions);
        Assert.Equal(canonicalType, dimension.Type);
        Assert.Equal(new[] { PublicId(7) }, dimension.Ids);
        Assert.False(dimension.IncludeDescendants);
    }

    [Fact]
    public void ScopeDimensionParserPreservesOrderAndRepeatedTypes()
    {
        var dimensions = CertificationScope.ParseDimensions($$"""
            {
              "dimensions": [
                { "type": "OrganizationUnit", "ids": ["{{PublicId(10)}}"], "includeDescendants": false },
                { "type": "Position", "ids": ["{{PublicId(20)}}"] },
                { "type": "Position", "ids": ["{{PublicId(30)}}"] }
              ]
            }
            """);

        Assert.Equal(new[] { "OrganizationUnit", "Position", "Position" }, dimensions.Select(x => x.Type));
        Assert.False(dimensions[0].IncludeDescendants);
        Assert.Equal(new[] { PublicId(20) }, dimensions[1].Ids);
        Assert.Equal(new[] { PublicId(30) }, dimensions[2].Ids);
    }

    [Fact]
    public void ScopeDimensionParserRejectsMoreThanEightDimensions()
    {
        var json = JsonSerializer.Serialize(new
        {
            dimensions = Enumerable.Range(1, 9).Select(id => new { type = "Position", ids = new[] { PublicId(id) } })
        });

        var error = Assert.Throws<ArgumentException>(() => CertificationScope.ParseDimensions(json));
        Assert.Contains("máximo 8 dimensiones", error.Message);
    }

    [Fact]
    public void ScopeDimensionParserRejectsUnknownDimensionTypes()
    {
        var error = Assert.Throws<ArgumentException>(() => CertificationScope.ParseDimensions($$"""
            { "dimensions": [{ "type": "UnknownDimension", "ids": ["{{PublicId(1)}}"] }] }
            """));

        Assert.Contains("no está soportada", error.Message);
    }

    [Fact]
    public void EvidenceCoverageRequiresTheExactAccountAndConnector()
    {
        var sqlFact = Fact(
            7,
            70,
            2,
            "PERM-SQL",
            expected: Required("Position", "Cajero", "Requerido por posición")) with
        {
            TechnicalPlatformId = 2
        };
        var completePairs = new HashSet<(long AccountId, long ConnectorId)> { (70, 10) };

        Assert.False(CertificationEvidenceCoverage.IsAvailable(
            sqlFact,
            11,
            completePairs));

        Assert.True(CertificationEvidenceCoverage.IsAvailable(
            sqlFact,
            10,
            completePairs));

        Assert.False(CertificationEvidenceCoverage.IsAvailable(
            sqlFact with { AccountId = 71 }, 10, completePairs));
        Assert.False(CertificationEvidenceCoverage.IsAvailable(
            sqlFact with { AccountId = null }, 10, completePairs));
    }

    [Theory]
    [InlineData("TechnicalRole", "Missing")]
    [InlineData("TechnicalPermission", "Missing")]
    [InlineData("TechnicalRole", "Excess")]
    [InlineData("TechnicalPermission", "Excess")]
    [InlineData("TechnicalPermission", "Compliant")]
    [InlineData("TechnicalPermission", "NotEvaluable")]
    public void ExplainsTheAccessWithItsFrozenNameAndCodeWithoutChangingTheResult(string kind, string comparison)
    {
        var fact = Fact(7, 70, 707, "SATCS_ADMIN",
            expected: comparison == "Excess" ? null : Required("FormalPositionRole", "Administrador PAM", "Requerido por su puesto"),
            observed: comparison is "Excess" or "Compliant" ? Observed("PlatformConnector", "SATCS") : null,
            evidenceAvailable: comparison != "NotEvaluable") with
        {
            AccessKind = kind, AccessDisplayName = "Administrador de SAT"
        };

        var evaluation = Assert.Single(_engine.Evaluate([fact], CertificationScope.All));

        Assert.Equal(comparison, evaluation.AccessComparisonResult);
        Assert.Contains("Administrador de SAT (SATCS_ADMIN)", evaluation.EvaluationExplanation);
        Assert.DoesNotContain("PlatformConnector:", evaluation.EvaluationExplanation);
        Assert.Equal("Administrador de SAT", evaluation.AccessDisplayName);
        Assert.Equal("SATCS_ADMIN", evaluation.AccessCode);
        if (comparison is "Excess" or "Compliant")
        {
            Assert.Contains("conector de plataforma: SATCS (referencia externa: SATCS)", evaluation.EvaluationExplanation);
            Assert.Equal("PlatformConnector", Assert.Single(evaluation.ObservedSources).SourceType);
        }
    }

    [Fact]
    public void ConfirmedAbsentAccountKeepsElevenMissingPermissionsAndOneRootIncidentWithoutGrantRecommendation()
    {
        var recipient = new CertificationRecipientResolutionSnapshot(
            CertificationRecipientResolutionStatuses.Resolved, "", PublicId(707), "APP", "Aplicación",
            PublicId(202), "AD", "Active Directory", 1, PublicId(70), "fsosa", "Verified", "stable-fsosa", "ObjectGuid", "dominio");
        var facts = Enumerable.Range(1, 11).Select(index => Fact(7, 70, 707, $"PERM-{index}",
            expected: Required("Position", "Cajero", "Requerido por posición"), evidenceAvailable: false) with
        {
            RecipientResolution = recipient,
            ExternalAccountAbsenceConfirmed = true
        }).ToArray();

        var evaluations = _engine.Evaluate(facts, CertificationScope.All);
        Assert.Equal(11, evaluations.Count);
        Assert.All(evaluations, evaluation =>
        {
            Assert.Equal(CertificationAccessComparisonResults.Missing, evaluation.AccessComparisonResult);
            Assert.Equal(CertificationEvaluationReasonCodes.ExternalAccountAbsent, evaluation.EvaluationReasonCode);
            Assert.Equal("ResolveExternalAccountAndRecapture", evaluation.Recommendation);
            Assert.True(evaluation.EvidenceAvailable);
        });
        var incident = Assert.Single(CertificationPersonIncidentProjector.Project(evaluations));
        Assert.Equal(11, incident.AffectedAccessCount);
        Assert.Equal("Cuenta externa ausente", incident.Title);
        Assert.All(evaluations, evaluation => Assert.Equal(incident.Id, CertificationPersonIncidentProjector.IncidentId(evaluation)));
        var metrics = CertificationPersonResultSemantics.Consolidate(evaluations.Select(evaluation =>
            new CertificationPersonAccessOutcome(evaluation.AccessComparisonResult, evaluation.EvaluationReasonCode, evaluation.AccessKind)));
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, metrics.Status);
        Assert.Equal(11, metrics.TotalItems);
        Assert.Equal(11, metrics.EvaluatedCount);
        Assert.Equal(11, metrics.FindingCount);
        Assert.Equal(0, metrics.NotEvaluableCount);
        Assert.True(metrics.SourceEvidenceComplete);
        Assert.False(metrics.RecipientCoverageComplete);

        var otherAccount = evaluations[0] with { AccountId = 71 };
        var otherConnector = evaluations[0] with { RecipientResolution = recipient with { ConnectorId = PublicId(203) } };
        Assert.Equal(3, CertificationPersonIncidentProjector.Project(evaluations.Concat([otherAccount, otherConnector]).ToArray()).Count);
        var discovery = evaluations[0] with
        {
            CanonicalKey = "discovery", AccountId = null, BusinessApplicationId = null, Expected = false,
            AccessKind = CertificationAccessKinds.AccountDiscovery, AccessCode = $"DISCOVERY_{recipient.ConnectorId:N}",
            AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable,
            EvaluationReasonCode = "AccountDiscoveryMissingExternalAccount", RecipientResolution = null
        };
        var combined = evaluations.Append(discovery).ToArray();
        Assert.Equal(incident.Id, Assert.Single(CertificationPersonIncidentProjector.Project(combined)).Id);
    }

    [Theory]
    [InlineData(CertificationRecipientResolutionStatuses.Missing)]
    [InlineData(CertificationRecipientResolutionStatuses.Ambiguous)]
    public void AbsenceFlagCannotBypassUnresolvedRecipient(string status)
    {
        var fact = Fact(1, 11, 101, "REQUIRED", expected: Required("Position", "Cajero", "Requerido"), evidenceAvailable: false) with
        {
            ExternalAccountAbsenceConfirmed = true,
            RecipientResolution = new CertificationRecipientResolutionSnapshot(status,
                CertificationEvaluationReasonCodes.MissingRecipientAccount, PublicId(101), "APP", "Aplicación",
                PublicId(202), "AD", "Conector", 0, null, "", "", "", "", "")
        };
        var evaluation = Assert.Single(_engine.Evaluate([fact], CertificationScope.All));
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, evaluation.AccessComparisonResult);
        Assert.NotEqual(CertificationEvaluationReasonCodes.ExternalAccountAbsent, evaluation.EvaluationReasonCode);
        Assert.NotEqual("GrantOrValidate", evaluation.Recommendation);
    }

    [Fact]
    public void EmptyEvidenceWithoutExactAccountProofStaysNotEvaluableAndKnownInventoryUsesPermissionReason()
    {
        var unknown = Fact(1, 11, 101, "REQUIRED", expected: Required("Position", "Cajero", "Requerido"), evidenceAvailable: false);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable,
            Assert.Single(_engine.Evaluate([unknown], CertificationScope.All)).AccessComparisonResult);
        var missing = Assert.Single(_engine.Evaluate([unknown with { EvidenceAvailable = true }], CertificationScope.All));
        Assert.Equal(CertificationAccessComparisonResults.Missing, missing.AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.PermissionNotObserved, missing.EvaluationReasonCode);
        Assert.Empty(CertificationPersonIncidentProjector.Project([missing]));
        Assert.Equal(CertificationPersonResultStatuses.WithFindings,
            CertificationPersonResultSemantics.Consolidate([new CertificationPersonAccessOutcome(missing.AccessComparisonResult, missing.EvaluationReasonCode)]).Status);
    }

    [Fact]
    public void ConflictingAbsentAccountAndObservedAccessRequireNewEvidence()
    {
        var fact = Fact(1, 11, 101, "REQUIRED", expected: Required("Position", "Cajero", "Requerido"),
            observed: Observed("AD", "REQUIRED")) with
        {
            ExternalAccountAbsenceConfirmed = true,
            RecipientResolution = new CertificationRecipientResolutionSnapshot(
                CertificationRecipientResolutionStatuses.Resolved, "", PublicId(101), "APP", "Aplicación",
                PublicId(202), "AD", "Conector", 1, PublicId(11), "ana", "Verified", "stable-ana", "ObjectGuid", "dominio")
        };
        var evaluation = Assert.Single(_engine.Evaluate([fact], CertificationScope.All));
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, evaluation.AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.ConflictingAccountEvidence, evaluation.EvaluationReasonCode);
        Assert.False(evaluation.EvidenceAvailable);
    }

    [Fact]
    public async Task ProgressCountsUniqueScopedAccessesIncludingNotEvaluableWithoutChangingResults()
    {
        var compliant = Fact(1, 11, 101, "PROGRESS-OK", expected: Required("Position", "Puesto", "Requerido"),
            observed: Observed("SqlConnector", "PROGRESS-OK"));
        var unavailable = Fact(1, 11, 101, "PROGRESS-UNKNOWN", expected: Required("Position", "Puesto", "Requerido"),
            evidenceAvailable: false) with { AccessKind = CertificationAccessKinds.TechnicalRole };
        var facts = new[] { compliant, compliant with { ExpectedSources = [Required("DirectAssignment", "Directo", "Requerido")] },
            unavailable, Fact(2, 22, 101, "OUTSIDE", observed: Observed("SqlConnector", "OUTSIDE")),
            compliant with { AccessKind = CertificationAccessKinds.PlatformAccount, AccessCode = "CONTROL" } };
        var scope = CertificationScope.All with { PersonIds = new HashSet<long> { 1 } };
        var progress = new List<(int Current, int Total)>();
        var result = await _engine.EvaluateAsync(facts, scope, async (current, total, _) =>
        {
            await Task.Yield();
            progress.Add((current, total));
        });

        Assert.Equal(new[] { (0, 2), (1, 2), (2, 2) }, progress);
        Assert.Equal(JsonSerializer.Serialize(_engine.Evaluate(facts, scope)), JsonSerializer.Serialize(result));
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, ResultFor(result, "PROGRESS-UNKNOWN").AccessComparisonResult);
    }

    [Fact]
    public async Task CancellationStopsAccessProgressWithoutReportingRemainingAccessesAsProcessed()
    {
        using var cancellation = new CancellationTokenSource();
        var facts = Enumerable.Range(1, 10).Select(id => Fact(1, 11, 101, $"CANCEL-{id}",
            expected: Required("Position", "Puesto", "Requerido"))).ToArray();
        var progress = new List<int>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _engine.EvaluateAsync(facts, CertificationScope.All,
            (current, _, _) =>
            {
                progress.Add(current);
                if (current == 1) cancellation.Cancel();
                return Task.CompletedTask;
            }, cancellation.Token));
        Assert.Equal(new[] { 0, 1 }, progress);
    }

    [Fact]
    public async Task EmptyScopeReportsZeroWorkWithoutInventingAccesses()
    {
        var progress = new List<(int Current, int Total)>();
        var result = await _engine.EvaluateAsync([], CertificationScope.All, (current, total, _) =>
        {
            progress.Add((current, total));
            return Task.CompletedTask;
        });
        Assert.Empty(result);
        Assert.Equal(new[] { (0, 0) }, progress);
    }

    private static CertificationEvaluation ResultFor(
        IEnumerable<CertificationEvaluation> evaluations,
        string accessCode
    )
    {
        return evaluations.Single(x => x.AccessCode == accessCode);
    }

    private static CertificationAccessFact Fact(
        long? personId,
        long? accountId,
        long businessApplicationId,
        string accessCode,
        CertificationAccessSource? expected = null,
        CertificationObservedSource? observed = null,
        bool orphan = false,
        bool critical = false,
        bool evidenceAvailable = true
    )
    {
        return new(
            personId,
            accountId,
            1,
            2,
            3,
            10,
            businessApplicationId,
            CertificationAccessKinds.TechnicalPermission,
            Math.Abs(accessCode.GetHashCode()),
            accessCode,
            accessCode,
            critical ? "Critical" : "Medium",
            orphan,
            expected is null ? Array.Empty<CertificationAccessSource>() : new[] { expected },
            observed is null ? Array.Empty<CertificationObservedSource>() : new[] { observed },
            evidenceAvailable);
    }

    private static CertificationAccessSource Required(
        string type,
        string name,
        string reason
    )
    {
        return new(type, 1, name, name, reason, CertificationExpectedStates.Required);
    }

    private static CertificationAccessSource Forbidden(
        string type,
        string name,
        string reason
    )
    {
        return new(type, 1, name, name, reason, CertificationExpectedStates.Forbidden);
    }

    private static CertificationObservedSource Observed(
        string type,
        string reference
    )
    {
        return new(type, 1, 1, reference, reference, DateTimeOffset.UtcNow, reference);
    }
}

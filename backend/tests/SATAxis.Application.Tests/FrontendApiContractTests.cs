using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class FrontendApiContractTests
{
    private static readonly Regex TemplateExpression = new(
        @"\$\{[^{}]*(?:\{[^{}]*\}[^{}]*)*\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ApiResourceLiteral = new(
        @"api\.(?<operation>list|get|create|update|remove)(?:<[^>]*>)?\(\s*(?<quote>['""])(?<resource>[^'""]+)\k<quote>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void EveryStaticFrontendApiPathMatchesABackendRoute()
    {
        var repositoryRoot = FindRepositoryRoot();
        var frontendRoot = Path.Combine(repositoryRoot, "frontend", "src");
        var backendRoutes = ControllerRoutes()
            .Concat(new[]
            {
                "/api/health",
                "/api/health/ping",
                "/api/hubs/executionqueue",
                "/api/hubs/governedoperations"
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var usages = Directory.EnumerateFiles(frontendRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.EndsWith(".test.ts", StringComparison.OrdinalIgnoreCase)
                           && !path.EndsWith(".test.tsx", StringComparison.OrdinalIgnoreCase)
                           && !path.EndsWith(".spec.ts", StringComparison.OrdinalIgnoreCase)
                           && !path.EndsWith(".spec.tsx", StringComparison.OrdinalIgnoreCase))
            .SelectMany(path => ExtractPaths(path)
                .Select(apiPath => new ApiUsage(Path.GetRelativePath(repositoryRoot, path), apiPath)))
            .Where(usage => !IsGenericClientTemplate(usage.Path))
            .Distinct()
            .OrderBy(usage => usage.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(usage => usage.Source, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var missing = usages
            .Where(usage => !backendRoutes.Any(route => RouteMatches(route, usage.Path)))
            .Select(usage => $"{usage.Source}: {usage.Path}")
            .ToArray();

        Assert.True(missing.Length == 0,
            "El frontend contiene llamadas sin contrato HTTP en la API:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void CriticalDynamicFrontendActionsHaveBackendContracts()
    {
        var routes = ControllerRoutes().ToArray();
        var expected = new[]
        {
            "/api/configuration/demo/load",
            "/api/configuration/demo/activate",
            "/api/configuration/demo/deactivate",
            "/api/configuration/demo/remove",
            "/api/executionqueue/control/pause",
            "/api/executionqueue/control/resume",
            "/api/executionqueue/control/reload",
            "/api/executionqueue/control/restartservice",
            "/api/executionqueue/{id}/retry",
            "/api/executionqueue/{id}/pause",
            "/api/executionqueue/{id}/resume",
            "/api/executionqueue/{id}/cancel",
            "/api/certificationworkbench/runs/{runId}/verify",
            "/api/scheduledjobs/queue/pause",
            "/api/scheduledjobs/queue/resume",
            "/api/scheduledjobs/{id}/enable",
            "/api/scheduledjobs/{id}/disable",
            "/api/scheduledjobs/{id}/runnow",
            "/api/agile/personroleassignments/{id}",
            "/api/securitymatrices/{id}/versions",
            "/api/securitymatrices/{id}/approve",
            "/api/securitymatrices/{id}/reject",
            "/api/securitymatrices/{id}/publish",
            "/api/persons/{id}/organizationalassignments/details",
            "/api/persons/{id}/positions/details",
            "/api/persons/{id}/update",
            "/api/persons/{personId}/applicationconnectoraccountrecipients/accounts",
            "/api/persons/{personId}/applicationconnectoraccountrecipients/accounts/{accountId}/connectors",
            "/api/persons/{personId}/applicationconnectoraccountrecipients/accounts/{accountId}/update",
            "/api/persons/{personId}/applicationconnectoraccountrecipients/accounts/{accountId}/applications/{businessApplicationId}/connectors/{connectorId}/unlink"
        };

        var missing = expected
            .Where(expectedRoute => !routes.Any(candidate => RouteMatches(candidate, expectedRoute)))
            .ToArray();

        Assert.True(missing.Length == 0,
            "Faltan contratos backend para acciones dinámicas del frontend:\n" + string.Join("\n", missing));
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonAccountCreationAndEditingUseTheirOwnFormsAndGovernedContracts()
    {
        var root = FindRepositoryRoot();
        string ReadPerson(params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "frontend", "src", "features", "persons" }.Concat(parts).ToArray()));
        var creation = ReadPerson("accounts", "components", "editor", "CreateAccountModal.tsx");
        var edition = ReadPerson("accounts", "components", "editor", "EditAccountModal.tsx");
        var mutation = ReadPerson("accounts", "hooks", "usePersonAccountMutations.ts");
        var form = ReadPerson("form", "components", "PersonForm.tsx");
        var repository = ReadPerson("api", "identityGovernanceRepository.ts");
        Assert.Contains("Replicar en el resto de conectores requeridos", creation, StringComparison.Ordinal);
        Assert.Contains("AccountDerivedAccessAccordion", edition, StringComparison.Ordinal);
        Assert.Contains("useUnsavedChangesGuard", edition, StringComparison.Ordinal);
        Assert.Contains("createGovernedPersonAccounts(cleanPersonId", mutation, StringComparison.Ordinal);
        Assert.Contains("saveAccountModel(cleanPersonId, account.id", mutation, StringComparison.Ordinal);
        Assert.Contains("notes: payload.notes?.trim() || null", mutation, StringComparison.Ordinal);
        Assert.Contains("isPrivileged: payload.isPrivileged ?? false", mutation, StringComparison.Ordinal);
        Assert.Contains("!isCreate", form, StringComparison.Ordinal);
        Assert.Contains("applicationconnectoraccountrecipients/accounts/${accountId}/applications/${businessApplicationId}/connectors/${connectorId}/unlink", repository, StringComparison.Ordinal);
        Assert.Contains("applicationconnectoraccountrecipients/accounts/${accountId}/connectors", repository, StringComparison.Ordinal);
        Assert.Contains("method: 'PATCH'", repository, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonIntegralCreationShowsAndSendsOptionalNotes()
    {
        var root = FindRepositoryRoot();
        var panel = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "persons", "form", "components", "PersonDataTab.tsx"));
        var mapper = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "persons", "form", "domain", "personFormMappers.ts"));

        Assert.Contains("htmlFor=\"person-notes\"", panel, StringComparison.Ordinal);
        Assert.Contains("value={formData.notes}", panel, StringComparison.Ordinal);
        Assert.Contains("notes: ''", mapper, StringComparison.Ordinal);
        Assert.Contains("notes: values.notes.trim() || null", mapper, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonDetailUsesTheCurrentOrganizationalAssignmentRoute()
    {
        var repositoryRoot = FindRepositoryRoot();
        var frontendRoot = Path.Combine(repositoryRoot, "frontend", "src");
        var sources = Directory.EnumerateFiles(frontendRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
            .Select(path => new
            {
                Path = Path.GetRelativePath(repositoryRoot, path),
                Text = File.ReadAllText(path)
            })
            .ToArray();

        var obsolete = sources
            .Where(source => source.Text.Contains("/positions/details", StringComparison.Ordinal))
            .Select(source => source.Path)
            .ToArray();
        Assert.True(obsolete.Length == 0,
            "El frontend todavía usa la ruta histórica de posiciones de Persona:\n" + string.Join("\n", obsolete));

        var current = sources
            .Where(source => source.Text.Contains("/organizationalassignments/details", StringComparison.Ordinal))
            .Select(source => source.Path.Replace('\\', '/'))
            .ToArray();
        Assert.DoesNotContain("frontend/src/features/persons/api/peopleRepository.ts", current);
        Assert.Contains("frontend/src/features/persons/organization/api/personOrganizationRepository.ts", current);
        Assert.Contains("frontend/src/features/org-tree/api/orgTreePersonRepository.ts", current);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void IdentityGovernanceAvoidsBootstrapCatalogDownloadsAndUsesRegisteredPersonRoutes()
    {
        var repositoryRoot = FindRepositoryRoot();
        var repository = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "frontend",
            "src",
            "features",
            "persons",
            "api",
            "peopleRepository.ts"));

        var personAbmRepository = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "frontend",
            "src",
            "features",
            "persons",
            "api",
            "personAbmRepository.ts"));

        Assert.DoesNotContain("api.list<AnyRecord>(\"applications\"", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<AnyRecord>(\"businessapplications\"", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("businessapplicationtechnicalplatforms", repository, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("businessapplicationtechnicalplatforms", personAbmRepository, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("applicationPlatformLinks(applications.items)", repository, StringComparison.Ordinal);
        Assert.Contains("CreateIntegralPersonRequest", personAbmRepository, StringComparison.Ordinal);
        Assert.Contains("/api/persons/integral", personAbmRepository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<", personAbmRepository, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/connectors/operationallist?page=1&pageSize=500", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<AnyRecord>(\"connectors\"", repository, StringComparison.Ordinal);
        var identityRepository = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "persons", "api", "identityGovernanceRepository.ts"));
        Assert.Contains("/api/persons/${personId}/applicationconnectoraccountrecipients", identityRepository, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ApplicationCatalogUsesRegisteredTechnicalAccessModelRoute()
    {
        var repositoryRoot = FindRepositoryRoot();
        var repository = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "frontend",
            "src",
            "features",
            "business-applications",
            "api",
            "businessApplicationRepository.ts"));

        Assert.Contains("`/api/technicalaccessmodels/applications/${businessApplicationId}`", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<AnyRecord>('accounttechnicalpermissionassignments'", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<AnyRecord>('accounttechnicalroleassignments'", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.list<AnyRecord>('technicalrolepermissions'", repository, StringComparison.Ordinal);
    }

    [Fact]
    public void CampaignConsoleRoutesAreStableAndUnambiguous()
    {
        var routes = ControllerRoutes().ToArray();
        var expected = new[]
        {
            "/api/certificationcampaigns/operational",
            "/api/certificationcampaigns/executions",
            "/api/certificationcampaigns/{campaignId}/detail",
            "/api/certificationcampaigns/{campaignId}/execute",
            "/api/certificationcampaigns/runs/{runId}",
            "/api/certificationcampaigns/runs/{runId}/hierarchy/search",
            "/api/certificationcampaigns/runs/{runId}/items/{itemId}/annotations",
            "/api/certificationcampaigns/runs/{runId}/items/{itemId}/annotations/{annotationId}/attachment",
            "/api/certificationcampaigns/runs/{runId}/retryfailedsources"
        };

        foreach (var route in expected)
        {
            Assert.Contains(routes, candidate => RouteMatches(candidate, route));
        }
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CampaignRunDetailUsesOnlyArtifactsFromTheSelectedExecution()
    {
        var repositoryRoot = FindRepositoryRoot();
        var hook = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "hooks", "useCampaigns.ts"));
        var summary = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "components", "CampaignRunSummary.tsx"));
        var presentation = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "domain", "campaignPresentation.ts"));
        var findingPresentation = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "domain", "certificationFindings.ts"));
        var contracts = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Application", "Certification", "CertificationEvaluation.cs"));
        var runItemViewProjector = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Services",
                "CertificationRunItemViewProjector.cs"
            )
        );

        Assert.Contains("/api/certificationcampaigns/runs/${id}", hook, StringComparison.Ordinal);
        Assert.Contains("/api/certificationcampaigns/runs/${id}/retryfailedsources", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/certificationcampaigns/${campaignId}/detail", hook, StringComparison.Ordinal);
        Assert.Contains("detail.evidenceSources", summary, StringComparison.Ordinal);
        Assert.Contains("campaignRunMetrics(run, items, accessDeviations)", summary, StringComparison.Ordinal);
        Assert.Contains("NotEvaluableCount", presentation, StringComparison.Ordinal);
        Assert.Contains("Reintentar fuentes fallidas", summary, StringComparison.Ordinal);
        Assert.Contains("runStatus === 'noevidence' || (evaluated === 0 && notEvaluable > 0)", summary, StringComparison.Ordinal);
        Assert.Contains("noEvidence ? 'Sin evidencia' : severityLabel(maximumSeverity)", summary, StringComparison.Ordinal);
        Assert.Contains("No hubo evidencia para evaluar desvíos", summary, StringComparison.Ordinal);
        Assert.Contains("CertificationRunFindingsTable", summary, StringComparison.Ordinal);
        Assert.Contains("deviation.itemId", findingPresentation, StringComparison.Ordinal);
        Assert.Contains("evaluation.certificationItemId", findingPresentation, StringComparison.Ordinal);
        Assert.Contains("detail.coverage?.platforms", summary, StringComparison.Ordinal);
        Assert.Contains("detail.coverage?.organizationUnits", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("coverageRows(", presentation, StringComparison.Ordinal);
        Assert.DoesNotContain("populationCoverageRows(", presentation, StringComparison.Ordinal);
        Assert.Contains("Cobertura por unidad organizativa", summary, StringComparison.Ordinal);
        Assert.Contains("string TechnicalPlatformName = \"\"", contracts, StringComparison.Ordinal);
        Assert.Contains("string OrganizationUnitName = \"\"", contracts, StringComparison.Ordinal);
        Assert.Contains(
            "TechnicalPlatformName = discoveryPlatform?.TechnicalPlatformName ?? HistoricalTechnicalPlatformName(",
            runItemViewProjector,
            StringComparison.Ordinal);
        Assert.Contains(
            "OrganizationUnitName = primaryFormal?.OrganizationPath.LastOrDefault()?.Name",
            runItemViewProjector,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "OrganizationUnitName = organizationUnit?.Name",
            runItemViewProjector,
            StringComparison.Ordinal);
        Assert.Contains("account: 'Cuenta'", presentation, StringComparison.Ordinal);
        Assert.Contains("technicalplatform: 'Plataforma Técnica'", presentation, StringComparison.Ordinal);
        Assert.Contains("application: 'Aplicación'", presentation, StringComparison.Ordinal);
        Assert.Contains("technicalpermission: 'Permiso técnico'", presentation, StringComparison.Ordinal);
        Assert.Contains("agilerole: 'Rol Agile'", presentation, StringComparison.Ordinal);
        Assert.Contains("text(scope, 'Summary', 'summary'", summary, StringComparison.Ordinal);
        Assert.Contains("DataTableColDef<EvidenceSourceTableRow>[]", summary, StringComparison.Ordinal);
        Assert.Contains("t(row.connectorType)", summary, StringComparison.Ordinal);
        Assert.Contains("evidenceSourceMessage(row, row.evidenceAvailable)", summary, StringComparison.Ordinal);
        Assert.Contains("t(deviation.recommendation)", findingPresentation, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CertificationDraftRouteAndSharedUnsavedChangesProtectionRemainAvailable()
    {
        var routes = ControllerRoutes().ToArray();
        Assert.Contains(routes, candidate =>
            RouteMatches(candidate, "/api/certificationworkbench/draft"));

        var repositoryRoot = FindRepositoryRoot();
        var api = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "certification-process", "services", "certificationProcessApi.ts"));
        var form = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "certification-process", "components", "form", "CertificationProcessForm.tsx"));
        Assert.Contains("/api/certificationworkbench/draft", api, StringComparison.Ordinal);
        Assert.Contains("useUnsavedChangesBeforeUnload", form, StringComparison.Ordinal);
        Assert.Contains("confirmDiscardUnsavedChanges", form, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationDraftHttpContractsPreserveOwnershipAndCloning()
    {
        var get = typeof(CertificationWorkbenchController).GetMethod("GetDraftForEdit")!;
        var update = typeof(CertificationWorkbenchController).GetMethod("UpdateDraft")!;
        var clone = typeof(CertificationWorkbenchController).GetMethod("CloneAsDraft")!;
        Assert.Equal("campaigns/{id}/edit", get.GetCustomAttribute<HttpGetAttribute>()?.Template);
        Assert.Equal("campaigns/{id}/draft", update.GetCustomAttribute<HttpPutAttribute>()?.Template);
        Assert.Equal("campaigns/{id}/clone", clone.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(typeof(PutCertificationCampaignDraftRequest), update.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(CertificationCampaignDraftRequest), clone.GetParameters()[1].ParameterType);
        var root = FindRepositoryRoot();
        string Source(string file) => File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", file));
        var service = Source("CertificationWorkbenchApplicationService.cs");
        var owner = Source("CertificationWorkbenchCampaignOwnerService.cs");
        var access = Source("CertificationWorkbenchCampaignAccessService.cs");
        var submit = Source("CertificationWorkbenchCampaignSubmissionService.cs");
        var editor = Source("CertificationWorkbenchCampaignEditorService.cs");
        var scope = Source("CertificationWorkbenchEditableScopeDefinitionBuilder.cs");
        Assert.Contains("La campaña original no fue modificada", service, StringComparison.Ordinal);
        Assert.Contains("ValidateOwnerPersonAsync(", owner, StringComparison.Ordinal);
        Assert.Contains("requireActiveSysUser: true", submit, StringComparison.Ordinal);
        Assert.Contains("x.PersonId == ownerPersonId.Value && x.IsActive", owner, StringComparison.Ordinal);
        Assert.Contains("ResolveCampaignOwnershipAsync", owner, StringComparison.Ordinal);
        Assert.Contains("_campaignAccessService.ValidateManageAccessAsync", service, StringComparison.Ordinal);
        Assert.Contains("ValidateManageAccessAsync(", access, StringComparison.Ordinal);
        Assert.Contains("SourceCertificationCampaignId = sourceCampaign?.Id", submit, StringComparison.Ordinal);
        Assert.Contains("x.CreationRequestId == requestId.Value", submit, StringComparison.Ordinal);
        Assert.Contains("JsonNode.DeepEquals(JsonNode.Parse(existing.ScopeJson), definition)", submit, StringComparison.Ordinal);
        Assert.Contains("existing.SourceCertificationCampaignId == sourceCampaign?.Id", submit, StringComparison.Ordinal);
        Assert.Contains("CertificationScopeDefinitionParser.Parse(definitionElement.GetRawText())", scope, StringComparison.Ordinal);
        Assert.Contains("scopeDefinition = editableScopeDefinition", editor, StringComparison.Ordinal);
        // El formulario y el PATCH se ejecutan en las pruebas actuales de navegación
        // y certificationDraftUpdate.test.ts; no se buscan fragmentos de páginas eliminadas.
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ScheduledCertificationChangesSynchronizeCampaignAndQueue()
    {
        var scheduleDraft = typeof(CertificationWorkbenchController).GetMethod("ScheduleDraft")
            ?? throw new InvalidOperationException("No se encontró la programación gobernada de borradores.");
        var reprogram = typeof(CertificationWorkbenchController).GetMethod("ReprogramScheduled")
            ?? throw new InvalidOperationException("No se encontró la reprogramación gobernada.");
        var cancel = typeof(CertificationWorkbenchController).GetMethod("CancelScheduled")
            ?? throw new InvalidOperationException("No se encontró la cancelación gobernada.");
        Assert.Equal("campaigns/{id}/schedule", scheduleDraft.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal("campaigns/{id}/schedule", reprogram.GetCustomAttribute<HttpPutAttribute>()?.Template);
        Assert.Equal("campaigns/{id}/cancel", cancel.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(typeof(CertificationCampaignInitialScheduleRequest), scheduleDraft.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(PutCertificationCampaignScheduleRequest), reprogram.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(CertificationCampaignCancelRequest), cancel.GetParameters()[1].ParameterType);

        var repositoryRoot = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchApplicationService.cs"));
        var oneTimeSchedulingService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchOneTimeSchedulingService.cs"
            )
        );
        var schedulingSources = string.Join(
            Environment.NewLine,
            service,
            oneTimeSchedulingService
        );
        var queueService = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs"));
        var hook = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "hooks", "useCampaigns.ts"));
        var table = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "features", "campaigns", "components", "CampaignsTable.tsx"));

        Assert.Contains("_db.ExecuteTransactionAsync", schedulingSources, StringComparison.Ordinal);
        Assert.Contains("queueItem.AvailableAt = startAt.Value", oneTimeSchedulingService, StringComparison.Ordinal);
        Assert.Contains("queueItem.Status = ExecutionQueueStatuses.Cancelled", oneTimeSchedulingService, StringComparison.Ordinal);
        Assert.Contains("pendingJobs.Count != 1", oneTimeSchedulingService, StringComparison.Ordinal);
        Assert.Contains("CancelPendingCertificationAsync", queueService, StringComparison.Ordinal);
        Assert.Contains("/api/certificationworkbench/campaigns/${id}/schedule", hook, StringComparison.Ordinal);
        Assert.Contains("method: 'POST'", hook, StringComparison.Ordinal);
        Assert.Contains("/api/certificationworkbench/campaigns/${id}/cancel", hook, StringComparison.Ordinal);
        Assert.Contains("requestSchedule", table, StringComparison.Ordinal);
        Assert.Contains("Reprogramar", table, StringComparison.Ordinal);
        Assert.Contains("Cancelar programación", table, StringComparison.Ordinal);
        Assert.Contains("sataxisPrompt", table, StringComparison.Ordinal);
        Assert.Contains("sataxisAlert", table, StringComparison.Ordinal);
        Assert.DoesNotContain("window.prompt", table, StringComparison.Ordinal);
        Assert.DoesNotContain("to=\"/scheduled-jobs\">Programar", table, StringComparison.Ordinal);
        // La cancelación del Monitor se acredita con SQL real y pruebas de capacidades de la UI.
    }

    [Fact]
    public void CertificationWorkbenchBoundaryUsesOnlyPublicIdentifiers()
    {
        var repositoryRoot = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationWorkbenchApplicationService.cs"));
        var scopeBuilder = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchScopeBuilder.cs"
            )
        );
        var campaignOwnerService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchCampaignOwnerService.cs"
            )
        );
        var campaignSubmissionService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchCampaignSubmissionService.cs"
            )
        );
        var campaignAccessService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchCampaignAccessService.cs"
            )
        );
        var campaignEditorService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchCampaignEditorService.cs"
            )
        );
        var campaignQueueService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchCampaignQueueService.cs"
            )
        );
        var recurrenceSchedulingService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchRecurrenceSchedulingService.cs"
            )
        );
        var oneTimeSchedulingService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchOneTimeSchedulingService.cs"
            )
        );
        var recurrenceControlService = File.ReadAllText(
            Path.Combine(
                repositoryRoot,
                "backend",
                "src",
                "SATAxis.Infrastructure",
                "Operations",
                "CertificationWorkbenchRecurrenceControlService.cs"
            )
        );
        var workbenchBoundarySources = string.Join(
            Environment.NewLine,
            service,
            scopeBuilder,
            campaignOwnerService,
            campaignSubmissionService,
            campaignAccessService,
            campaignEditorService,
            campaignQueueService,
            recurrenceSchedulingService,
            oneTimeSchedulingService,
            recurrenceControlService
        );

        Assert.DoesNotContain(
            "\"numericId\"",
            workbenchBoundarySources,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "LongArrayProp",
            workbenchBoundarySources,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "LongProp",
            workbenchBoundarySources,
            StringComparison.Ordinal
        );
        Assert.Matches(
            "GuidArrayProp\\(\\s*payload,\\s*\\\"personIds\\\"",
            scopeBuilder
        );
        Assert.Matches(
            "GuidArrayProp\\(\\s*payload,\\s*\\\"connectorIds\\\"",
            scopeBuilder
        );
    }

    [Fact]
    public void ExecutionQueueDoesNotExposeItsInternalEnqueueContract()
    {
        var publicActionParameters = typeof(ExecutionQueueController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .SelectMany(method => method.GetParameters())
            .ToArray();

        Assert.DoesNotContain(publicActionParameters, parameter => parameter.ParameterType == typeof(EnqueueExecutionRequest));
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ExecutionQueueRealtimeSummaryEventsMatchFrontendHandlers()
    {
        var repositoryRoot = FindRepositoryRoot();
        var publisher = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Api", "Services", "ExecutionQueueRealtimePublisher.cs"));
        var governedNotifier = File.ReadAllText(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Api", "Services", "GovernedOperationsRealtimeNotifier.cs"));
        var provider = File.ReadAllText(Path.Combine(repositoryRoot, "frontend", "src", "shared", "governed-operations", "ExecutionQueueRealtimeProvider.tsx"));

        Assert.Contains("SendAsync(\"queueMetrics\"", publisher, StringComparison.Ordinal);
        Assert.Contains("SendAsync(\"queueJobs\"", publisher, StringComparison.Ordinal);
        Assert.Contains("SendAsync(\"executionQueueProgressChanged\"", publisher, StringComparison.Ordinal);
        Assert.Contains("_governedOperations.PublishAsync", publisher, StringComparison.Ordinal);
        Assert.Contains("\"governedOperationsDelta\"", governedNotifier, StringComparison.Ordinal);
        Assert.DoesNotContain("\"governedOperationsChanged\"", governedNotifier, StringComparison.Ordinal);
        Assert.DoesNotContain("queueRunningItems", publisher, StringComparison.Ordinal);
        Assert.Contains("nextConnection.on('queueMetrics'", provider, StringComparison.Ordinal);
        Assert.Contains("nextConnection.on('queueJobs'", provider, StringComparison.Ordinal);
        Assert.Contains("nextConnection.on('executionQueueProgressChanged'", provider, StringComparison.Ordinal);
        Assert.Contains("nextConnection.on('governedOperationsDelta'", provider, StringComparison.Ordinal);
        Assert.DoesNotContain("nextConnection.on('governedOperationsChanged'", provider, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileAssignmentRetirementAndExactValidityPlansUseDistinctSemanticRoutes()
    {
        var routes = ControllerRoutes().ToArray();
        foreach (var action in new[] { "pause", "remove" })
        {
            Assert.DoesNotContain($"/api/agile/personroleassignments/{{id}}/{action}", routes);
        }
        foreach (var action in new[] { "close", "cancelclosure", "cancel" })
            Assert.Contains($"/api/agile/personroleassignments/{{id}}/{action}", routes);

        var retirement = typeof(AgileEnterpriseController)
            .GetMethod(nameof(AgileEnterpriseController.RemovePersonAgileRoleAssignment));
        Assert.NotNull(retirement);
        Assert.Equal("personroleassignments/{id}", retirement.GetCustomAttribute<HttpDeleteAttribute>()?.Template);
        Assert.DoesNotContain("ChangeAssignmentState", Enum.GetNames<SATAxis.Application.Agile.AgileCommand>());
    }

    private static IEnumerable<string> ControllerRoutes()
    {
        var controllerBase = typeof(ControllerBase);
        var assembly = typeof(AuthController).Assembly;
        foreach (var controller in assembly.GetTypes()
                     .Where(type => !type.IsAbstract
                                    && controllerBase.IsAssignableFrom(type)
                                    && type.Name.EndsWith("Controller", StringComparison.Ordinal)))
        {
            var prefixes = controller.GetCustomAttributes<RouteAttribute>(true)
                .Select(attribute => attribute.Template ?? string.Empty)
                .DefaultIfEmpty(string.Empty)
                .ToArray();

            var methods = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(method => method.GetCustomAttribute<NonActionAttribute>(true) is null)
                .Select(method => new
                {
                    Method = method,
                    Http = method.GetCustomAttributes<HttpMethodAttribute>(true).ToArray()
                })
                .Where(item => item.Http.Length > 0);

            foreach (var method in methods)
            {
                foreach (var http in method.Http)
                {
                    var actionTemplate = http.Template ?? string.Empty;
                    if (actionTemplate.StartsWith("~/", StringComparison.Ordinal)
                        || actionTemplate.StartsWith("/", StringComparison.Ordinal))
                    {
                        yield return NormalizeRoute(actionTemplate.TrimStart('~', '/'), controller, method.Method);
                        continue;
                    }

                    foreach (var prefix in prefixes)
                    {
                        yield return NormalizeRoute(Combine(prefix, actionTemplate), controller, method.Method);
                    }
                }
            }
        }
    }

    private static IEnumerable<string> ExtractPaths(string path)
    {
        var text = File.ReadAllText(path);
        foreach (var literal in ExtractApiLiterals(text))
        {
            var raw = literal;
            var queryIndex = raw.IndexOfAny(['?', '#']);
            if (queryIndex >= 0) raw = raw[..queryIndex];
            raw = raw.Replace("\\/", "/", StringComparison.Ordinal);
            raw = Regex.Replace(raw, "/+", "/");
            if (raw.Length > 1) raw = raw.TrimEnd('/');
            if (raw.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) yield return raw;
        }

        foreach (Match match in ApiResourceLiteral.Matches(text))
        {
            var operation = match.Groups["operation"].Value;
            var resource = match.Groups["resource"].Value.Trim('/');
            var suffix = operation is "get" or "update" or "remove" ? "/{id}" : string.Empty;
            yield return $"/api/{resource}{suffix}";
        }
    }

    [Theory]
    [InlineData("`/api/accesschangetasks${qs ? `?${qs}` : ''}`", "/api/accesschangetasks")]
    [InlineData("`/api/accessgovernancepolicies/catalog/technicalactions${query ? `?${query}` : ''}`", "/api/accessgovernancepolicies/catalog/technicalactions")]
    [InlineData("`/api/accounts/${encodeURIComponent(id ?? '')}/queue`", "/api/accounts/{value}/queue")]
    [InlineData("'/api/accounts?search=Juan'", "/api/accounts?search=Juan")]
    public void ApiLiteralExtractionKeepsNestedTemplateExpressionsOutOfRoutes(string source, string expected)
        => Assert.Equal(expected, Assert.Single(ExtractApiLiterals(source)));

    private static IEnumerable<string> ExtractApiLiterals(string text)
    {
        for (var start = 0; start < text.Length; start++)
        {
            if (text[start] is not ('\'' or '"' or '`')
                || !text.AsSpan(start + 1).StartsWith("/api/", StringComparison.Ordinal)) continue;
            var end = ReadLiteralEnd(text, start);
            var path = new System.Text.StringBuilder();
            for (var index = start + 1; index < end; index++)
            {
                if (text[start] == '`' && text[index] == '$' && index + 1 < end && text[index + 1] == '{')
                {
                    // Un valor ocupa un segmento sólo después de '/'. Una interpolación
                    // adjunta al segmento es una composición dinámica, no una ruta fija.
                    if (path.Length > 0 && path[^1] == '/') path.Append("{value}");
                    index = ReadInterpolationEnd(text, index + 1);
                }
                else path.Append(text[index]);
            }
            yield return path.ToString();
            start = end;
        }
    }

    private static int ReadLiteralEnd(string text, int start)
    {
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] == '\\') { index++; continue; }
            if (text[index] == text[start]) return index;
            if (text[start] == '`' && text[index] == '$' && index + 1 < text.Length && text[index + 1] == '{')
                index = ReadInterpolationEnd(text, index + 1);
        }
        throw new InvalidOperationException("La ruta de API contiene un literal sin cierre.");
    }

    private static int ReadInterpolationEnd(string text, int start)
    {
        var depth = 1;
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] is '\'' or '"' or '`') index = ReadLiteralEnd(text, index);
            else if (text[index] == '{') depth++;
            else if (text[index] == '}' && --depth == 0) return index;
        }
        throw new InvalidOperationException("La ruta de API contiene una expresión sin cierre.");
    }

    private static bool IsGenericClientTemplate(string path)
    {
        return path.Contains("{value}", StringComparison.Ordinal)
           && (path.Contains("/api/{value}", StringComparison.OrdinalIgnoreCase)
               || path.Contains("/api/${resource}", StringComparison.OrdinalIgnoreCase));
    }

    private static bool RouteMatches(
        string routeTemplate,
        string frontendPath
    )
    {
        var route = NormalizeForMatch(routeTemplate);
        var path = NormalizeForMatch(frontendPath);
        var routeSegments = route.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var pathSegments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (routeSegments.Length != pathSegments.Length) return false;

        for (var index = 0; index < routeSegments.Length; index++)
        {
            var left = routeSegments[index];
            var right = pathSegments[index];
            if (IsParameter(left) || IsParameter(right)) continue;
            if (!string.Equals(left, right, StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    private static string NormalizeForMatch(string value)
    {
        var clean = value.Trim().TrimStart('~').Trim('/');
        clean = Regex.Replace(clean, @"\{([^}:?]+)(?::[^}?]+)?\??\}", "{$1}");
        clean = TemplateExpression.Replace(clean, "{value}");
        return clean;
    }

    private static bool IsParameter(string value)
    {
        return value.StartsWith('{') && value.EndsWith('}');
    }

    private static string Combine(
        string prefix,
        string action
    )
    {
        var left = prefix.Trim('/');
        var right = action.Trim('/');
        if (left.Length == 0) return right;
        if (right.Length == 0) return left;
        return left + "/" + right;
    }

    private static string NormalizeRoute(
        string route,
        Type controller,
        MethodInfo action
    )
    {
        var controllerName = controller.Name.EndsWith("Controller", StringComparison.Ordinal)
            ? controller.Name[..^"Controller".Length]
            : controller.Name;
        return "/" + route
            .Replace("[controller]", controllerName, StringComparison.OrdinalIgnoreCase)
            .Replace("[action]", action.Name, StringComparison.OrdinalIgnoreCase)
            .Trim('/');
    }



    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }

    private sealed record ApiUsage(
        string Source,
        string Path
    );
}

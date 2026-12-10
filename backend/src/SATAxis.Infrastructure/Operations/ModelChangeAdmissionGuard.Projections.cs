using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static bool IsAccountNote(Proposal proposal)
        => proposal.EntityType == nameof(Account) && proposal.OperationType == ExecutionOperationTypes.UpdateAttributes
            && proposal.OperationVariant == LocalDescriptiveModelChange.Variant
            && proposal.UpdateIntent?.ChangedProperties is ["notes"] && proposal.PersonIds is not { Count: > 0 }
            && proposal.LinkedUserCommandJson is null;

    // Sólo se etiqueta lo que el aplicador realmente vuelve a comprobar.
    // La ausencia de proyección conserva la reserva completa de contratos anteriores.
    private static IReadOnlyList<ModelChangeAdmissionScope> ProjectScopes(Proposal proposal,
        IReadOnlyList<ModelChangeAdmissionScope> scopes)
    {
        var attributes = proposal.OperationType == ExecutionOperationTypes.UpdateAttributes;
        var fields = proposal.UpdateIntent?.ChangedProperties;
        var companyProfile = attributes && proposal.EntityType == nameof(Company)
            && fields is { Count: > 0 } && fields.All(CompanyFields.Contains);
        var notes = attributes && proposal.EntityType == nameof(Person) && fields is ["notes"];
        var contact = attributes && proposal.EntityType == nameof(Person) && proposal.SupportsDelta
            && proposal.OperationVariant == AccessChangeTaskApplicationService.LocalPersonProfileVariant
            && !notes && ModelFieldDelta.IsContactOrNotes(proposal.UpdateIntent);
        var identity = proposal.EntityType is nameof(BusinessProcess) or nameof(OrganizationUnitType) or nameof(CostCenter)
            && HasProjection(proposal.ModelDefinitionJson, "identityOnly");
        var membership = proposal.EntityType == nameof(CostCenter)
            && HasProjection(proposal.ModelDefinitionJson, "membershipOnly");
        var owners = proposal.EntityType == nameof(TechnicalPlatform)
            && proposal.ModelDefinitionJson?.Contains("profile-v1:", StringComparison.Ordinal) == true;
        var technicalOnly = proposal.EntityType == nameof(BusinessApplication)
            && proposal.OperationVariant == BusinessApplicationManagementService.ModelVariant
            && HasProjection(proposal.ModelDefinitionJson, "independentApplicationDescription");
        var appDescription = proposal.EntityType == nameof(BusinessApplication) && attributes && proposal.SupportsDelta
            && proposal.OperationVariant == BusinessApplicationManagementService.LocalProfileVariant && fields is ["description"];
        var referenceProfile = proposal.EntityType == nameof(AccessGovernancePolicy)
            && HasProjection(proposal.ModelDefinitionJson, "referenceProfile");
        var publication = proposal.EntityType == nameof(SecurityMatrix) && proposal.OperationType == ExecutionOperationTypes.PublishVersion;
        var catalogDescription = attributes && proposal.SupportsDelta && fields is ["description"]
            && proposal.EntityType is nameof(TechnicalPlatform) or nameof(TechnicalRole) or nameof(TechnicalPermission) or nameof(Connector);
        if (!(companyProfile || notes || contact || identity || membership || owners || technicalOnly || appDescription
            || publication || referenceProfile || catalogDescription || IsAccountNote(proposal))) return scopes;
        return scopes.Select(scope =>
        {
            var projection = (scope.EntityType, scope.Writes) switch
            {
                (nameof(BusinessApplication) or nameof(TechnicalPlatform) or nameof(Person), false) when publication => "matrix-target",
                (nameof(BusinessApplication) or nameof(TechnicalPlatform) or nameof(TechnicalRole)
                    or nameof(TechnicalPermission) or nameof(Connector), false) when referenceProfile => "policy-target",
                (_, true) when catalogDescription && scope.EntityType == proposal.EntityType
                    && scope.EntityId == proposal.EntityId => "catalog-description",
                (nameof(BusinessApplication), false) when technicalOnly && scope.EntityId == proposal.EntityId => "technical-profile",
                (nameof(BusinessApplication), true) when appDescription && scope.EntityId == proposal.EntityId => "application-description",
                (nameof(Company), true) when companyProfile && scope.EntityId == proposal.EntityId => "company-profile",
                (nameof(Company), false) when identity => "company-identity",
                (nameof(Person), true) when notes && scope.EntityId == proposal.EntityId => "person-notes",
                (nameof(Person), true) when contact && scope.EntityId == proposal.EntityId => "person-contact",
                (nameof(Person), false) when IsAccountNote(proposal) => "account-holder",
                (nameof(Person), false) when membership => "center-membership",
                (nameof(Person), false) when owners => "platform-owner",
                _ => null
            };
            return scope with { Projection = projection };
        }).ToArray();
    }

    private static bool HasProjection(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        using var data = JsonDocument.Parse(json);
        return data.RootElement.ValueKind == JsonValueKind.Object
            && data.RootElement.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;
    }

    private static bool IndependentProjection(ModelChangeAdmissionScope read, ModelChangeAdmissionScope write)
        => !read.Writes && write.Writes && read.EntityType == write.EntityType && read.EntityId == write.EntityId
            && (read.EntityType, read.Projection, write.Projection) is
                (nameof(Company), "company-identity", "company-profile")
                or (nameof(BusinessApplication), "technical-profile", "application-description")
                or (nameof(BusinessApplication), "policy-target", "application-description")
                or (nameof(TechnicalPlatform) or nameof(TechnicalRole) or nameof(TechnicalPermission) or nameof(Connector),
                    "policy-target", "catalog-description")
                or (nameof(BusinessApplication), "matrix-target", "application-description")
                or (nameof(TechnicalPlatform), "matrix-target", "catalog-description")
                or (nameof(Person), "matrix-target", "person-notes" or "person-contact")
                or (nameof(Person), "account-holder", "person-notes" or "person-contact")
                or (nameof(Person), "center-membership", "person-contact")
                or (nameof(Person), "center-membership" or "platform-owner", "person-notes");
}

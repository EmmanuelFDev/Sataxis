using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.PersonFunctions;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class PersonFunctionPreviewPermissionsTests
{
    [Fact]
    public async Task DraftPreviewRequiresThePermissionForItsOwnResourceAndOperation()
    {
        var policy = new PreviewPolicy();
        var draft = new PersonFunctionDraftRequest(nameof(TechnicalPlatform), Guid.NewGuid(), null, new Dictionary<string, Guid?>());
        var reader = new PersonFunctionPoliciesController(policy, new Grants(TechnicalPlatformPermissions.Read));
        Assert.IsType<ForbidResult>((await reader.PreviewDraft(draft, default)).Result);

        var editor = new PersonFunctionPoliciesController(policy,
            new Grants(TechnicalPlatformPermissions.Read, TechnicalPlatformPermissions.UpdateAttributes, BusinessApplicationPermissions.Read));
        Assert.IsType<ForbidResult>((await editor.PreviewDraft(draft with { EntityId = null }, default)).Result);
        Assert.IsType<ForbidResult>((await editor.PreviewDraft(draft with { EntityType = nameof(BusinessApplication) }, default)).Result);
        Assert.Equal(0, policy.DraftCalls);

        var result = Assert.IsType<OkObjectResult>((await editor.PreviewDraft(draft, default)).Result);
        var preview = Assert.IsType<PersonFunctionPolicyPreview>(result.Value);
        Assert.Equal(1, preview.TotalConflicts);
        Assert.DoesNotContain("Detalle de otro recurso", preview.Messages);
        Assert.Equal(1, policy.DraftCalls);
    }

    private sealed class PreviewPolicy : IPersonFunctionPolicyService
    {
        public int DraftCalls { get; private set; }
        public Task<bool> GetAllowMultipleAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<PersonFunctionPolicyPreview> PreviewExclusiveAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new PersonFunctionPolicyPreview(0, []));
        public Task<PersonFunctionPolicyPreview> PreviewDraftAsync(PersonFunctionDraftRequest request, CancellationToken cancellationToken = default)
        {
            DraftCalls++;
            return Task.FromResult(new PersonFunctionPolicyPreview(2, ["Detalle de otro recurso"]));
        }
    }

    private sealed class Grants(params string[] keys) : IResourcePermissionEvaluator
    {
        public Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(keys);
        public Task RequireAsync(IEnumerable<string> required, CancellationToken cancellationToken)
            => required.All(keys.Contains) ? Task.CompletedTask : Task.FromException(new UnauthorizedAccessException());
    }
}

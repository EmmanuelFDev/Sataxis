using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    internal const string LocalPersonProfileVariant = "LocalPersonProfile";

    internal static bool IsLocalPersonProfile(UpdateIntent? intent) => intent is { ChangedProperties.Count: > 0 }
        && intent.ChangedProperties.All(property => property is "firstName" or "lastName" or "email" or "notes"
            or "documentNumber" or "employeeNumber" or "companyId" or "costCenterId" or "employmentType" or "hireDate");

    private async Task<string> ApplyLocalPersonProfileAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var root = payload.RootElement;
        var intent = root.GetProperty("updateIntent").Deserialize<UpdateIntent>();
        if (request.EntityType != nameof(Person) || root.GetProperty("operationVariant").GetString() != LocalPersonProfileVariant
            || !IsLocalPersonProfile(intent) || _audit is null)
            throw new InvalidOperationException("La ficha no autoriza aplicar el perfil local de la Identidad.");
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var change = ModelDefinitionApplication.FromRequest(request);
        var person = await _db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == request.EntityId && !x.IsDeleted && !x.CreationPending, ct);
        var before = PersonUpdateSnapshot.Capture(person);
        var proposed = JsonSerializer.Deserialize<PersonUpdateSnapshot>(change.AfterJson)
            ?? throw new InvalidOperationException("La ficha no conserva el perfil aprobado.");
        if (ModelFieldDelta.Enabled(root))
        {
            var original = JsonSerializer.Deserialize<PersonUpdateSnapshot>(change.BeforeJson)
                ?? throw new InvalidOperationException("La ficha no conserva el perfil original.");
            change.RequireBaseVersion(Convert.ToBase64String(original.RowVersion));
            proposed = ModelFieldDelta.MergePerson(original, proposed, before, intent!);
        }
        else
        {
            change.RequireVersion(person.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(before), change.BeforeJson);
        }
        GovernedModelUpdateIntent.RequireChangedProperties(intent!,
            GovernedProfileUpdateIntent.Describe(before, proposed, intent!.RequestedProperties).ChangedProperties);
        change.RequireOperations(root, PersonProfileModelCommand.Operations(before, proposed));
        await GovernedProfileUpdateValidation.ValidateAsync(_db, person, proposed, ct);
        var displayName = string.Join(' ', new[] { proposed.FirstName, proposed.LastName }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (PersonUpdateSnapshot.ChangesUserProfile(intent)
            && await SysUserIdentityProfileSynchronization.ApplyAsync(_db, person.Id, proposed.Email, displayName, ct) is { } error)
            throw new InvalidOperationException(error);
        proposed.ApplyTo(person);
        person.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var effective = PersonUpdateSnapshot.Capture(person);
        await _audit.WriteOperationReasonAsync("Update", nameof(Person), person.PublicId, before, effective,
            change.OperationReason.Reason, change.OperationReason.Context, ct, module: "IAM", category: "Identidades",
            message: "Se aplicó el cambio aprobado de la Identidad.");
        await FormalCatalogNotice.CaptureAsync(_db, person, [request.OperationType], [], ct,
            beforeValues: before, request: request, afterValues: effective);
        return JsonSerializer.Serialize(effective);
    }
}

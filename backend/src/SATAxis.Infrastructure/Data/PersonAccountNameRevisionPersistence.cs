using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

internal static class PersonAccountNameRevisionPersistence
{
    internal static void Apply(EntityEntry<BaseEntity> entry, Person person)
    {
        var original = entry.State == EntityState.Added ? "{}" : (string)entry.Property(nameof(Person.AccountNameInputRevisionsJson)).OriginalValue!;
        person.AccountNameInputRevisionsJson = original;
        var revisions = JsonSerializer.Deserialize<Dictionary<string, Guid>>(original) ?? [];
        var changed = false;
        foreach (var (property, variable) in new[]
        {
            (nameof(Person.EmployeeNumber), "EmployeeNumber"), (nameof(Person.FirstName), "FirstName"),
            (nameof(Person.LastName), "LastName"), (nameof(Person.Email), "Email")
        })
        {
            if (entry.State == EntityState.Added || !Equals(entry.Property(property).OriginalValue, entry.Property(property).CurrentValue))
            { revisions[variable] = Guid.NewGuid(); changed = true; }
        }
        if (changed) person.AccountNameInputRevisionsJson = JsonSerializer.Serialize(revisions);
    }
}

using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class PersonCreationPendingPersistence
{
    internal static async Task ValidateAsync(SataxisDbContext db, CancellationToken ct)
    {
        var entries = db.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray();
        foreach (var entry in entries)
            foreach (var foreignKey in entry.Metadata.GetForeignKeys().Where(x => x.PrincipalEntityType.ClrType == typeof(Person)))
                if (foreignKey.DependentToPrincipal is { } navigation
                    && entry.Reference(navigation.Name).TargetEntry?.Entity is Person { CreationPending: true } person
                    && db.PersonDefinitionExecution?.PersonId != person.Id)
                    throw new InvalidOperationException("La Identidad tiene un alta pendiente; no puede recibir otras relaciones antes de su aplicación completa.");
        var references = entries.SelectMany(entry => entry.Metadata.GetForeignKeys()
            .Where(fk => fk.PrincipalEntityType.ClrType == typeof(Person))
            .SelectMany(fk => fk.Properties)
            .Where(property => entry.State == EntityState.Added || entry.Property(property.Name).IsModified)
            .Select(property => entry.Property(property.Name).CurrentValue))
            .OfType<long>().Where(x => x > 0).Distinct().ToArray();
        if (references.Length == 0) return;
        var pending = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => references.Contains(x.Id) && x.CreationPending && !x.IsDeleted)
            .Select(x => x.Id).ToArrayAsync(ct);
        if (pending.Any(id => db.PersonDefinitionExecution?.PersonId != id))
            throw new InvalidOperationException("La Identidad tiene un alta pendiente; no puede recibir cuentas, asignaciones ni otras relaciones hasta su aplicación completa.");
    }
}

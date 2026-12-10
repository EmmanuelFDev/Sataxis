namespace SATAxis.Infrastructure.Diagnostics;

// Sólo cantidades y nombres del modelo; nunca valores de las entidades.
internal sealed record IdentityTrackedEntityType(
    string EntityType,
    int Entities,
    int Unchanged,
    int Added,
    int Modified,
    int Deleted,
    int ScalarPropertiesPerEntity,
    int ForeignKeysPerEntity,
    int ReferenceNavigationsPerEntity,
    int CollectionNavigationsPerEntity);

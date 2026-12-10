using SATAxis.Domain.Common;

namespace SATAxis.Application.TestData.Sets.Demo;

/// <summary>Identidades estables propias de Demo, incluidas las definiciones copiadas con GUID fijo.</summary>
public static class DemoTestDataPublicIds
{
    public static Guid For<TEntity>(params string[] keyParts) where TEntity : PublicEntity
        => TestDataPublicIds.ForSet<TEntity>(DemoTestDataSetDefinition.Identifier, keyParts);

    public static Guid FromDefaultId(Guid sourcePublicId)
        => TestDataPublicIds.ForSet<PublicEntity>(DemoTestDataSetDefinition.Identifier, sourcePublicId.ToString("N"));
}

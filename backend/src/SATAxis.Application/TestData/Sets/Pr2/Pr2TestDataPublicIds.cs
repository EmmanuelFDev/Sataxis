using SATAxis.Domain.Common;

namespace SATAxis.Application.TestData.Sets.Pr2;

public static class Pr2TestDataPublicIds
{
    public static Guid For<TEntity>(params string[] keyParts) where TEntity : PublicEntity
        => TestDataPublicIds.ForSet<TEntity>(Pr2TestDataSetDefinition.Identifier, keyParts);

    public static Guid FromDefaultId(Guid sourcePublicId)
        => TestDataPublicIds.ForSet<PublicEntity>(Pr2TestDataSetDefinition.Identifier, sourcePublicId.ToString("N"));
}

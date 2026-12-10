using System.Text.Json;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

public static class AgileStructureUpdateContract
{
    public static SaveAgileStructureRequest FromModel(AgileStructureModel m) =>
        new(m.Code, m.Name, m.Description, m.Objective, m.Status, m.ValidFrom, m.ValidTo, m.TribeId,
            m.OwnerPersonId, m.ProductOwnerPersonId, m.TechnicalLeadPersonId, m.FunctionalOwnerPersonId,
            m.SponsorOrganizationUnitId, m.RowVersion, null) { BusinessProcessIds = m.BusinessProcessIds };

    public static DateTimeOffset? Date(DateTimeOffset? value) =>
        value?.ToUniversalTime();

    public static UpdateIntent Describe(string kind, AgileStructureModel before, SaveAgileStructureRequest after)
    {
        var previous = FromModel(before);
        var proposed = after with { Reason = null };
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return kind switch
        {
            AgileStructureKinds.Tribe => PartialUpdateContract<PutAgileTribeRequest>.Describe(
                PutAgileTribeRequest.From(previous), PutAgileTribeRequest.From(proposed), options, after.RequestedProperties),
            AgileStructureKinds.Squad => PartialUpdateContract<PutAgileSquadRequest>.Describe(
                PutAgileSquadRequest.From(previous), PutAgileSquadRequest.From(proposed), options, after.RequestedProperties),
            AgileStructureKinds.Chapter => PartialUpdateContract<PutAgileChapterRequest>.Describe(
                PutAgileChapterRequest.From(previous), PutAgileChapterRequest.From(proposed), options, after.RequestedProperties),
            AgileStructureKinds.Guild => PartialUpdateContract<PutAgileGuildRequest>.Describe(
                PutAgileGuildRequest.From(previous), PutAgileGuildRequest.From(proposed), options, after.RequestedProperties),
            _ => throw new InvalidOperationException("Tipo de estructura Agile inválido.")
        };
    }
}

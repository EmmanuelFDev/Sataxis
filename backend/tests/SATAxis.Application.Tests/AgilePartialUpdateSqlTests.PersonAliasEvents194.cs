namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe", false, "Structure"), InlineData("Tribe", true, "Structure")]
    [InlineData("Squad", false, "Structure"), InlineData("Squad", true, "Structure")]
    [InlineData("Chapter", false, "Structure"), InlineData("Chapter", true, "Structure")]
    [InlineData("Guild", false, "Structure"), InlineData("Guild", true, "Structure")]
    [InlineData("Tribe", false, "Role"), InlineData("Tribe", true, "Role")]
    [InlineData("Squad", false, "Role"), InlineData("Squad", true, "Role")]
    [InlineData("Chapter", false, "Role"), InlineData("Chapter", true, "Role")]
    [InlineData("Guild", false, "Role"), InlineData("Guild", true, "Role")]
    public async Task PersonAgileAliasEvents194ApplyTheirActualPolicyAndKeepOneCauseWithAssignedAccess(
        string kind, bool queued, string aliasEntry)
        => await VerifyAssignedAgileEvents194Async(kind, queued, aliasEntry);
}

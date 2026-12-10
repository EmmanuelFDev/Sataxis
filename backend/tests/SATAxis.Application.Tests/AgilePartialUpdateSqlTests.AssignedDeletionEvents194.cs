namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> AssignedAgileDeletions194()
    {
        foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role", "Configuration" })
            foreach (var governed in new[] { false, true }) yield return [kind, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(AssignedAgileDeletions194)), Trait("Category", "LiveConnector")]
    public async Task AssignedAgileDeletionEvent194WaitsForItsActualWorkerAndPreservesAnotherAccessOrigin(string kind, bool governed)
        => await VerifyAssignedAgileStateEvents194Async(kind, false, governed, true);
}

namespace SATAxis.Application.Tests;

public sealed partial class AssignedIdentityAccountEvents194SqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task AssignedProfileAndStateEvent194HaveOneSharedResultAndPreserveTheAccessCause(bool activating, bool governed)
        => await VerifyAssignedIdentityAccountStateEvents194Async("Person", activating, governed, true);
}

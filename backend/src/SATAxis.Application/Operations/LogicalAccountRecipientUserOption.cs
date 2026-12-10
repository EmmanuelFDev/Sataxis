using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record LogicalAccountRecipientUserOption(Guid Id, string Username, string? PersonName, bool Eligible);

public sealed record LogicalAccountRecipientUserOptions(
    PagedResult<LogicalAccountRecipientUserOption> Users, LogicalAccountRecipientUserOption? Selected);

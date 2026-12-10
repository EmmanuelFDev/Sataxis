namespace SATAxis.Application.Notifications;

public sealed record ApproverSearchPageDto(IReadOnlyList<ApproverSearchItemDto> Items, int Total, int Page, int PageSize);

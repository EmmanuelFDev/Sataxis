namespace SATAxis.Application.Notifications;

public sealed class NotificationListRequest : NotificationSelectionRequest
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? Cursor { get; set; }
    public string SortBy { get; set; } = "date";
    public string SortDir { get; set; } = "desc";
}

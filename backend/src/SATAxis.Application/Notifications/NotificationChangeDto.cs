namespace SATAxis.Application.Notifications;

public sealed record NotificationChangeDto(string Field, string Before, string After)
{
    public bool AfterHasValue { get; init; } = true;
    public string ValueType { get; init; } = "Text";
    public bool IsNewValue { get; init; }
    public NotificationValueDto? BeforeValue { get; init; }
    public NotificationValueDto? AfterValue { get; init; }
}

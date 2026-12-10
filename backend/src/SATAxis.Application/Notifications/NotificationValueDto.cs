namespace SATAxis.Application.Notifications;

/// <summary>Presentación pública de una fotografía; no contiene comandos ni datos privados del modelo.</summary>
public sealed record NotificationValueDto(string Kind, IReadOnlyList<NotificationValueItemDto> Items);

public sealed record NotificationValueItemDto(string? Key, string Text,
    IReadOnlyList<NotificationValuePropertyDto> Properties, bool HasProtectedContent = false)
{
    public string Heading { get; init; } = "";
}

public sealed record NotificationValuePropertyDto(string Label, string Value, string ValueType = "Text");

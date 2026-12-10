namespace SATAxis.Application.Notifications;

/// <summary>Dato funcional breve; las fechas conservan su instante y usan la zona configurada de SATAxis.</summary>
public sealed record NotificationEventFactDto(string Label, string Value, string ValueType = "Text");

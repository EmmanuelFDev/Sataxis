namespace SATAxis.Application.Notifications;

/// <summary>Cifras congeladas al publicar el hecho. Las clases pueden solaparse y no se suman entre sí.</summary>
public sealed record NotificationMetricGroupDto(string Label, int Total, int? Completed = null, int? Failed = null,
    int? Warnings = null, int? Rejected = null, int? Cancelled = null, int? Pending = null);

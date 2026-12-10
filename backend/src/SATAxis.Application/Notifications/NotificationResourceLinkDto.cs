namespace SATAxis.Application.Notifications;

/// <summary>Destino de consulta existente y autorizado al abrir el aviso.</summary>
public sealed record NotificationResourceLinkDto(string Kind, Guid Id, string Label, Guid? ParentId = null);

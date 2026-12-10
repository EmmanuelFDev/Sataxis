namespace SATAxis.Application.Notifications;

public sealed record NotificationSettingsDto(Guid? GeneralTechnicalOwnerPersonId, int RetentionDays, string RowVersion = "",
    string GeneralTechnicalOwnerName = "");

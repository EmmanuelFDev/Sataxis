using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Operations;

internal static partial class NotificationEmailPreparation
{
    private static string DescribeChanges(NotificationContextDto? context)
        => context is null || context.Changes.Count == 0
            ? "El detalle de esta solicitud está disponible en SATAxis."
            : string.Join("\n", context.Changes.Select(change => context.ChangePresentation == NotificationChangePresentations.Values || change.IsNewValue
                ? $"• {change.Field}: {ChangeValue(change.AfterValue, change.After)}"
                : $"• {change.Field}: {ChangeValue(change.BeforeValue, change.Before)} → "
                    + (change.AfterHasValue ? ChangeValue(change.AfterValue, change.After) : "(retirado)")));

    private static string ChangeValue(NotificationValueDto? value, string fallback)
        => value is null ? string.IsNullOrWhiteSpace(fallback) ? "(sin valor)" : fallback
            : string.Join("; ", value.Items.Select(item => item.HasProtectedContent
                ? item.Text + " (contenido protegido)"
                : string.Join(" · ", new[] { item.Heading, item.Text }
                    .Concat(item.Properties.Select(property => property.Label + ": " + property.Value))
                    .Where(text => !string.IsNullOrWhiteSpace(text)))));
}

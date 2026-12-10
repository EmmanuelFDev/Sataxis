using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record EmailRecipient(long? UserId, long? PersonId, string Key, string Address, string Name, string Reason);

/// <summary>Prepara comunicaciones dentro del guardado de negocio. No guarda ni llama a SMTP.</summary>
internal static partial class NotificationEmailPreparation
{
    internal const string PublicBaseUrlKey = "ApplicationPublicBaseUrl";
    internal const int MaximumAutomaticAttempts = 5;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static bool NeedsTransaction(SataxisDbContext db) => !NotificationPublicationScope.IsSuppressed
        && db.ChangeTracker.Entries().Any(x => x.State is EntityState.Added or EntityState.Modified
            && x.Entity is ApprovalWorkflow or ApprovalWorkflowDecision or AccessRemediationTask
                or CertificationCampaignRun or ReportRun or NotificationOccurrence
                || x.State == EntityState.Modified && x.Entity is ExecutionQueueItem item
                    && item.JobType != ExecutionQueueTypes.Notification
                    && (x.Property(nameof(ExecutionQueueItem.Status)).IsModified || x.Property(nameof(ExecutionQueueItem.ResultJson)).IsModified));

    internal static async Task<IReadOnlyList<EmailRecipient>> RecipientsAsync(SataxisDbContext db,
        IEnumerable<long> userIds, IEnumerable<long> personIds, string reason, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        var users = await db.SysUsers.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.PersonId, x.Email, x.Username }).ToListAsync(ct);
        var peopleIds = personIds.Concat(users.Select(x => x.PersonId).OfType<long>()).Distinct().ToArray();
        var people = await db.Persons.AsNoTracking().Where(x => peopleIds.Contains(x.Id)).ToListAsync(ct);
        foreach (var local in db.Persons.Local.Where(x => peopleIds.Contains(x.Id) && !x.IsDeleted))
        {
            people.RemoveAll(x => x.Id == local.Id);
            people.Add(local);
        }
        var result = people.Select(person => new EmailRecipient(
            users.Where(user => user.PersonId == person.Id).Select(user => (long?)user.Id).Distinct().Count() == 1
                ? users.First(user => user.PersonId == person.Id).Id : null,
            person.Id, $"Person:{person.PublicId:D}", person.Email, person.FullName, reason)).ToList();
        result.AddRange(users.Where(user => user.PersonId is null)
            .Select(user => new EmailRecipient(user.Id, null, $"SysUser:{user.PublicId:D}", user.Email, user.Username, reason)));
        return result.DistinctBy(x => x.Key).ToArray();
    }

    internal static async Task<Dictionary<string, string>> ConfigurationAsync(SataxisDbContext db, CancellationToken ct)
    {
        var rows = await db.SystemParameters.AsNoTracking()
            .Where(x => x.Key.StartsWith("MailTemplate") || x.Key == "MailEnabled"
                || x.Key == PublicBaseUrlKey || x.Key == SystemTimeZoneParameter.Key)
            .Select(x => new { x.Key, x.Value }).ToListAsync(ct);
        var values = rows.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Value ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var entry in db.ChangeTracker.Entries<SystemParameter>().Where(x => x.State is EntityState.Added or EntityState.Modified))
            if (!entry.Entity.IsDeleted && (entry.Entity.Key.StartsWith("MailTemplate", StringComparison.Ordinal)
                || entry.Entity.Key is "MailEnabled" or PublicBaseUrlKey || entry.Entity.Key == SystemTimeZoneParameter.Key))
                values[entry.Entity.Key] = entry.Entity.Value ?? "";
        return values;
    }

    internal static async Task<Notification?> StageAsync(SataxisDbContext db, string type, string scopeKey,
        EmailDeliveryContext context, EmailRecipient recipient, CancellationToken ct)
    {
        var identity = $"email:v1:{context.EventKey}:{type}:{recipient.Key}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        if (db.Database.IsSqlServer() && db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.Email:" + key, ct);
        var existing = db.Notifications.Local.FirstOrDefault(x => x.DeliveryKey == key)
            ?? await db.Notifications.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.DeliveryKey == key, ct);
        if (existing is not null)
        {
            if (existing.EmailType != type || existing.RecipientKey != recipient.Key
                || ReadContext(existing).EventKey != context.EventKey)
                throw new InvalidOperationException("La clave de entrega de correo corresponde a otra identidad de negocio.");
            return existing;
        }
        var configuration = await ConfigurationAsync(db, ct);
        var frozen = context with { ReceiptReason = recipient.Reason };
        var notification = new Notification
        {
            Channel = "Email", DeliveryKey = key, EmailType = type, EmailScopeKey = scopeKey,
            RecipientKey = recipient.Key, RecipientPersonId = recipient.PersonId, RecipientSysUserId = recipient.UserId,
            RecipientEmail = recipient.Address.Trim().Length <= 320 ? recipient.Address.Trim() : "", SourceEntityType = context.SourceType,
            DeliveryContextJson = JsonSerializer.Serialize(frozen, JsonOptions)
        };
        db.Notifications.Add(notification);
        if (!bool.TryParse(configuration.GetValueOrDefault("MailEnabled"), out var enabled) || !enabled)
        {
            notification.Status = "Suppressed";
            notification.LastDeliveryErrorCode = "EMAIL_DISABLED";
            notification.LastAttemptOutcome = "Suppressed";
            return notification;
        }
        if (!IsValidAddress(notification.RecipientEmail))
        {
            notification.Status = "Suppressed";
            notification.LastDeliveryErrorCode = "EMAIL_RECIPIENT_INVALID";
            notification.LastAttemptOutcome = "Suppressed";
            return notification;
        }
        try
        {
            Compose(notification, frozen, recipient, configuration);
        }
        catch (InvalidOperationException)
        {
            notification.Status = "Failed";
            notification.LastAttemptOutcome = "CompositionFailed";
            notification.LastDeliveryErrorCode = "EMAIL_CONTENT_INVALID";
            return notification;
        }
        notification.ExecutionQueueItem = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.Notification, QueueName = ExecutionQueueNames.Notifications,
            EntityType = nameof(Notification), OperationType = "SendEmail", RequestSource = "SATAxis.Email",
            MaxAttempts = MaximumAutomaticAttempts, PriorityWeight = 80,
            PayloadJson = JsonSerializer.Serialize(new { channel = "Email", deliveryId = notification.PublicId }, JsonOptions)
        };
        db.ExecutionQueueItems.Add(notification.ExecutionQueueItem);
        return notification;
    }

    internal static void Compose(Notification notification, EmailDeliveryContext context, EmailRecipient recipient,
        IReadOnlyDictionary<string, string> configuration)
    {
        var definition = EmailTemplateCatalog.ForType(notification.EmailType);
        var zone = TimeZoneInfo.Utc;
        if (configuration.TryGetValue(SystemTimeZoneParameter.Key, out var zoneId) && !string.IsNullOrWhiteSpace(zoneId))
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
            catch (TimeZoneNotFoundException) { throw new InvalidOperationException("La zona horaria de los correos no es válida."); }
            catch (InvalidTimeZoneException) { throw new InvalidOperationException("La zona horaria de los correos no es válida."); }
        }
        var at = TimeZoneInfo.ConvertTime(context.OccurredAt, zone).ToString("dd/MM/yyyy HH:mm zzz", CultureInfo.GetCultureInfo("es-AR"));
        var values = new Dictionary<string, string>(context.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["reference"] = context.Reference, ["recipientName"] = recipient.Name,
            ["receiptReason"] = recipient.Reason, ["occurredAt"] = at, ["now"] = at,
            ["detailUrl"] = PublicUrl(configuration.GetValueOrDefault(PublicBaseUrlKey, ""), context.DetailPath)
        };
        values.TryAdd("subject", definition.Label);
        values.TryAdd("result", notification.EmailType switch
        {
            EmailNotificationTypes.ApprovalRequested => "Pendiente de aprobación",
            EmailNotificationTypes.ApprovalLevelCompleted => "Nivel aprobado",
            EmailNotificationTypes.RequestApproved => "Solicitud aprobada",
            EmailNotificationTypes.RequestRejected => "Solicitud rechazada",
            EmailNotificationTypes.RequestCancelled => "Solicitud cancelada",
            EmailNotificationTypes.OperationReasonRequested => "Motivo pendiente",
            EmailNotificationTypes.LogicalAccountResolutionRequested => "Cuenta receptora pendiente de resolución",
            _ => "No registrado en este aviso."
        });
        foreach (var common in EmailTemplateCatalog.CommonVariables) values.TryAdd(common, "");
        // Compatibilidad con hechos congelados antes de ampliar las variables de presentación.
        foreach (var variable in definition.Variables) values.TryAdd(variable, "");
        foreach (var optional in new[] { "requester", "operationReason", "decisionReason" })
            if (string.IsNullOrWhiteSpace(values.GetValueOrDefault(optional))) values[optional] = "No registrado en este aviso.";
        var subject = configuration.GetValueOrDefault(definition.SubjectParameter, definition.DefaultSubject);
        var body = configuration.GetValueOrDefault(definition.BodyParameter, definition.DefaultBody);
        if (string.IsNullOrWhiteSpace(subject)) subject = definition.DefaultSubject;
        if (string.IsNullOrWhiteSpace(body)) body = definition.DefaultBody;
        EmailTemplateRenderer.Validate(subject, EmailTemplateCatalog.AllowedVariables(definition));
        EmailTemplateRenderer.Validate(body, EmailTemplateCatalog.AllowedVariables(definition));
        notification.Subject = EmailTemplateRenderer.Subject(subject, values);
        notification.Body = EmailTemplateRenderer.Document(
            EmailTemplateRenderer.WithDetailLink(EmailTemplateRenderer.Html(body, values), values["detailUrl"]),
            configuration.GetValueOrDefault("MailTemplateFooter", ""));
    }

    internal static bool IsValidAddress(string value) => value.Length is > 0 and <= 320
        && !value.Contains('\r') && !value.Contains('\n')
        && MailAddress.TryCreate(value, out var address) && address.Address.Equals(value, StringComparison.OrdinalIgnoreCase);

    internal static string PublicUrl(string root, string path)
    {
        if (root.Any(char.IsControl) || !Uri.TryCreate(root, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidOperationException("Configure una URL pública absoluta HTTP(S), sin credenciales, consulta ni fragmento, para los enlaces de correo.");
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal))
            throw new InvalidOperationException("El destino del correo debe ser una ruta interna de SATAxis.");
        return root.TrimEnd('/') + path;
    }

    internal static string DetailPath(EmailDeliveryContext context)
        => $"/notifications/open?sourceType={Uri.EscapeDataString(context.SourceType)}&sourceId={context.SourceId:D}"
            + $"&resourceType={Uri.EscapeDataString(context.ResourceType)}&resourceId={context.ResourceId:D}"
            + (context.OccurrenceId is { } occurrenceId ? $"&occurrenceId={occurrenceId:D}" : "");

    internal static EmailDeliveryContext Context(NotificationOccurrence occurrence, string eventKey,
        IReadOnlyDictionary<string, string>? values = null) => new()
    {
        EventKey = eventKey, OccurrenceId = string.IsNullOrEmpty(occurrence.EventKey) ? null : occurrence.PublicId,
        SourceType = occurrence.SourceType, SourceId = occurrence.SourceId,
        WorkflowId = occurrence.ApprovalWorkflowId, Level = occurrence.ApprovalLevel,
        ResourceType = occurrence.ResourceType, ResourceId = occurrence.ResourceId,
        Reference = occurrence.Reference, OccurredAt = occurrence.OccurredAt,
        Variables = values ?? new Dictionary<string, string>
        {
            ["message"] = occurrence.Summary, ["subject"] = occurrence.Title, ["resource"] = occurrence.Reference
        }
    };

    internal static EmailDeliveryContext ReadContext(Notification notification)
        => JsonSerializer.Deserialize<EmailDeliveryContext>(notification.DeliveryContextJson, JsonOptions)
            ?? throw new InvalidOperationException("El correo no conserva su contexto de entrega.");
}

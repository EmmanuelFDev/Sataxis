using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Batch;

public sealed partial class NotificationJobProcessor : INotificationJobProcessor
{
    private const string DefaultTemplate = "<p>{{Message}}</p><p><strong>Proceso:</strong> {{JobType}} · <strong>Cola:</strong> {{QueueName}}</p>";
    private readonly SataxisDbContext _db;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly IConfigurationSecretProtector _secrets;

    public NotificationJobProcessor(
        SataxisDbContext db,
        IConfigurationSecretProtector secrets,
        ExternalOperationErrorDiagnostics? externalErrors = null
    )
    {
        _db = db;
        _externalErrors = externalErrors;
        _secrets = secrets;
    }

    public async Task<NotificationJobResult> ProcessAsync(
        NotificationJobRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.DeliveryId.HasValue)
            return await ProcessDurableAsync(request, cancellationToken);
        var recipientSysUserId = request.RecipientSysUserId is > 0 ? request.RecipientSysUserId : null;
        await EnsureRecipientExistsAsync(recipientSysUserId, cancellationToken);

        var settings = await ReadSettingsAsync(cancellationToken);
        var message = Compose(request, settings);
        var delivery = await DeliverAsync(request, message, settings, cancellationToken);

        var notification = new Notification
        {
            Channel = delivery.Channel,
            RecipientSysUserId = recipientSysUserId,
            Subject = message.Subject,
            Body = message.Body,
            SourceEntityType = request.SourceEntityType,
            SourceEntityId = request.SourceEntityId,
            Status = delivery.Status,
            SentAt = delivery.SentAt
        };
        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync(cancellationToken);

        return new NotificationJobResult(
            delivery.Success,
            notification.Id,
            notification.Channel,
            notification.Subject,
            notification.Status,
            notification.SentAt,
            delivery.Message);
    }

    private async Task EnsureRecipientExistsAsync(
        long? recipientSysUserId,
        CancellationToken cancellationToken
    )
    {
        if (recipientSysUserId is null)
        {
            return;
        }

        var exists = await _db.SysUsers.AsNoTracking()
            .AnyAsync(x => x.Id == recipientSysUserId.Value && !x.IsDeleted, cancellationToken);
        if (exists)
        {
            return;
        }

        throw new SataxisExecutionException(
            "NOTIFICATION_RECIPIENT_UNAVAILABLE",
            "El Usuario del Sistema destinatario no existe o fue eliminado.",
            retryable: false,
            userAction: "Corrija el destinatario y genere una nueva notificación.");
    }

    private async Task<DeliveryResult> DeliverAsync(
        NotificationJobRequest request,
        ComposedMessage message,
        MailSettings settings,
        CancellationToken cancellationToken
    )
    {
        var channel = Normalize(request.Channel, "InApp");
        if (!IsEmail(channel))
        {
            return new DeliveryResult("InApp", "Sent", true, DateTimeOffset.UtcNow, "Notificación registrada en SATAxis.");
        }

        if (!settings.Enabled)
        {
            return new DeliveryResult("Email", "Stored", true, null, "Notificación registrada; el envío por correo está deshabilitado.");
        }
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            return new DeliveryResult("Email", "PendingConfiguration", false, null, "Falta configurar el servidor SMTP.");
        }

        var recipients = await ResolveRecipientsAsync(request, settings, cancellationToken);
        if (recipients.Count == 0)
        {
            return new DeliveryResult("Email", "PendingRecipient", false, null, "No existen destinatarios válidos para la notificación.");
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = message.Subject,
            IsBodyHtml = true,
            BodyEncoding = Encoding.UTF8
        };
        EmailInlineImages.Apply(mail, BuildMailBody(message.Body, settings.Footer));
        foreach (var recipient in recipients)
        {
            mail.To.Add(recipient);
        }

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = settings.TimeoutMilliseconds
        };
        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, _secrets.Unprotect(settings.Password));
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var sendTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        sendTimeout.CancelAfter(settings.TimeoutMilliseconds);
        if (_externalErrors is null) await client.SendMailAsync(mail, sendTimeout.Token);
        else await _externalErrors.RunAsync(new("SMTP", "Enviar notificación", settings.Host),
            () => client.SendMailAsync(mail, sendTimeout.Token), client.Credentials is NetworkCredential credential ? [credential.Password] : [], sendTimeout.Token);
        return new DeliveryResult("Email", "Sent", true, DateTimeOffset.UtcNow, $"Correo enviado a {recipients.Count} destinatario(s).");
    }

    private async Task<IReadOnlyList<string>> ResolveRecipientsAsync(
        NotificationJobRequest request,
        MailSettings settings,
        CancellationToken cancellationToken
    )
    {
        var values = new List<string>();
        AddRecipients(values, ReadVariable(request.Variables, "recipientEmail", "email", "to"));
        if (request.DeliveryId.HasValue)
            return values.Where(IsValidMailAddress).Distinct(StringComparer.OrdinalIgnoreCase).Take(1).ToArray();

        if (request.RecipientSysUserId is > 0)
        {
            var userEmail = await _db.SysUsers.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Id == request.RecipientSysUserId.Value)
                .Select(x => x.Email)
                .FirstOrDefaultAsync(cancellationToken);
            AddRecipients(values, userEmail ?? string.Empty);
        }

        if (values.Count == 0)
        {
            AddRecipients(values, settings.DefaultRecipients);
        }
        return values
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(IsValidMailAddress)
            .ToArray();
    }

    private async Task<MailSettings> ReadSettingsAsync(
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.SystemParameters.AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Key, x.Value })
            .ToListAsync(cancellationToken);
        var map = rows.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var fromAddress = Read(map, "sataxis@localhost", "MailFromAddress", "NotificationFromAddress", "NotificationMailFromAddress");
        return new MailSettings(
            ReadBool(map, false, "MailEnabled", "NotificationEmailEnabled", "NotificationMailEnabled"),
            Read(map, string.Empty, "MailSmtpHost", "NotificationSmtpHost"),
            ReadInt(map, 587, 1, 65535, "MailSmtpPort", "NotificationSmtpPort"),
            ReadBool(map, false, "MailSmtpUseSsl", "NotificationSmtpUseSsl"),
            Read(map, string.Empty, "MailSmtpUser", "NotificationSmtpUsername"),
            Read(map, string.Empty, "MailSmtpPassword", "NotificationSmtpPassword"),
            IsValidMailAddress(fromAddress) ? fromAddress : "sataxis@localhost",
            Read(map, "SATAxis", "MailFromName", "NotificationFromName", "NotificationMailFromName"),
            Read(map, string.Empty, "MailDefaultRecipients", "NotificationDefaultRecipients", "NotificationMailDefaultRecipients"),
            Read(map, string.Empty, "MailTemplateFooter", "NotificationTemplateFooter"),
            ReadInt(map, 30_000, 1_000, 120_000, "MailSmtpTimeoutMilliseconds", "NotificationSmtpTimeoutMilliseconds"),
            Read(map, "Notificación SATAxis", "MailTemplateDefaultSubject"),
            Read(map, DefaultTemplate, "MailTemplateDefaultBody", "MailTemplateDefaultHtml"),
            Read(map, string.Empty, "MailTemplateNotificationSubject"),
            Read(map, string.Empty, "MailTemplateNotificationBody", "MailTemplateNotificationHtml"),
            Read(map, string.Empty, "MailTemplateReportSubject", "MailTemplateScheduledReportSubject"),
            Read(map, string.Empty, "MailTemplateReportBody", "MailTemplateScheduledReportBody", "MailTemplateScheduledReportHtml"),
            Read(map, string.Empty, "MailTemplateCampaignSubject"),
            Read(map, string.Empty, "MailTemplateCampaignBody"),
            Read(map, string.Empty, "MailTemplateErrorSubject"),
            Read(map, string.Empty, "MailTemplateErrorBody"));
    }

    private static ComposedMessage Compose(
        NotificationJobRequest request,
        MailSettings settings
    )
    {
        var variables = new Dictionary<string, string>(request.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["Message"] = request.Body,
            ["Subject"] = request.Subject,
            ["Footer"] = settings.Footer
        };
        // Los productores heredados no tienen el modelo de los correos de negocio.
        // Completar únicamente el catálogo conocido; una variable desconocida sigue siendo un error.
        foreach (var name in EmailTemplateCatalog.CommonVariables
            .Concat(EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Report, EmailTemplateCatalog.Campaign]).SelectMany(x => x.Variables))
            .Concat(["jobType", "queueName", "correlationId"]))
            variables.TryAdd(name, string.Empty);
        if (string.IsNullOrEmpty(variables["now"])) variables["now"] = DateTimeOffset.UtcNow.ToString("dd/MM/yyyy HH:mm zzz", System.Globalization.CultureInfo.GetCultureInfo("es-AR"));
        var template = SelectTemplate(settings, request.TemplateKey);
        var subject = EmailTemplateRenderer.Subject(string.IsNullOrWhiteSpace(template.Subject) ? request.Subject : template.Subject, variables);
        var body = EmailTemplateRenderer.Html(string.IsNullOrWhiteSpace(template.Body) ? request.Body : template.Body, variables);
        return new ComposedMessage(subject, body);
    }

    private static MailTemplate SelectTemplate(
        MailSettings settings,
        string key
    )
    {
        if (key.Equals("scheduled-report", StringComparison.OrdinalIgnoreCase)
            || key.Equals("report", StringComparison.OrdinalIgnoreCase)
            || key.Equals("scheduledjob", StringComparison.OrdinalIgnoreCase))
        {
            return new MailTemplate(Coalesce(settings.ReportSubject, settings.DefaultSubject), Coalesce(settings.ReportBody, settings.DefaultBody));
        }
        if (key.Equals("campaign", StringComparison.OrdinalIgnoreCase)
            || key.Equals("certification", StringComparison.OrdinalIgnoreCase))
        {
            return new MailTemplate(Coalesce(settings.CampaignSubject, settings.DefaultSubject), Coalesce(settings.CampaignBody, settings.DefaultBody));
        }
        if (key.Equals("error", StringComparison.OrdinalIgnoreCase)
            || key.Equals("failed", StringComparison.OrdinalIgnoreCase))
        {
            return new MailTemplate(Coalesce(settings.ErrorSubject, settings.DefaultSubject), Coalesce(settings.ErrorBody, settings.DefaultBody));
        }
        return new MailTemplate(Coalesce(settings.NotificationSubject, settings.DefaultSubject), Coalesce(settings.NotificationBody, settings.DefaultBody));
    }

    private static string BuildMailBody(
        string body,
        string footer
    )
    {
        var content = string.IsNullOrWhiteSpace(body) ? "Evento operativo SATAxis." : body.Trim();
        var html = LooksLikeHtml(content)
            ? content
            : $"<p>{WebUtility.HtmlEncode(content).Replace("\n", "<br />")}</p>";
        // Las entregas durables ya congelaron su documento y pie al ocurrir el hecho.
        return html.StartsWith("<!doctype html>", StringComparison.OrdinalIgnoreCase)
            ? html : EmailTemplateRenderer.Document(html, footer);
    }

    private static bool LooksLikeHtml(
        string value
    )
    {
        return value.Contains("<html", StringComparison.OrdinalIgnoreCase)
           || value.Contains("<body", StringComparison.OrdinalIgnoreCase)
           || value.Contains("<p", StringComparison.OrdinalIgnoreCase)
           || value.Contains("<br", StringComparison.OrdinalIgnoreCase)
           || value.Contains("<table", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddRecipients(
        ICollection<string> target,
        string raw
    )
    {
        foreach (var value in (raw ?? string.Empty).Split(new[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsValidMailAddress(value))
            {
                target.Add(value);
            }
        }
    }

    private static bool IsValidMailAddress(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        try { return new MailAddress(value.Trim()).Address.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static bool IsEmail(
        string value
    )
    {
        return value.Equals("Email", StringComparison.OrdinalIgnoreCase)
           || value.Equals("Mail", StringComparison.OrdinalIgnoreCase)
           || value.Equals("Correo", StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(
        string? value,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string Coalesce(
        string value,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string ReadVariable(
        IReadOnlyDictionary<string, string> values,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return string.Empty;
    }

    private static string Read(
        IReadOnlyDictionary<string, string> values,
        string fallback,
        params string[] keys
    )
    {
        return ReadVariable(values, keys) is { Length: > 0 } value ? value : fallback;
    }

    private static bool ReadBool(
        IReadOnlyDictionary<string, string> values,
        bool fallback,
        params string[] keys
    )
    {
        var value = ReadVariable(values, keys);
        return bool.TryParse(value, out var parsed) ? parsed : fallback;
    }

    private static int ReadInt(
        IReadOnlyDictionary<string, string> values,
        int fallback,
        int min,
        int max,
        params string[] keys
    )
    {
        var value = ReadVariable(values, keys);
        return int.TryParse(value, out var parsed) ? Math.Clamp(parsed, min, max) : fallback;
    }

    private sealed record DeliveryResult(
        string Channel,
        string Status,
        bool Success,
        DateTimeOffset? SentAt,
        string Message
    );
    private sealed record ComposedMessage(
        string Subject,
        string Body
    );
    private sealed record MailTemplate(
        string Subject,
        string Body
    );
    private sealed record MailSettings(
        bool Enabled,
        string Host,
        int Port,
        bool UseSsl,
        string Username,
        string Password,
        string FromAddress,
        string FromName,
        string DefaultRecipients,
        string Footer,
        int TimeoutMilliseconds,
        string DefaultSubject,
        string DefaultBody,
        string NotificationSubject,
        string NotificationBody,
        string ReportSubject,
        string ReportBody,
        string CampaignSubject,
        string CampaignBody,
        string ErrorSubject,
        string ErrorBody
    );
}

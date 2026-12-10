namespace SATAxis.Application.Notifications;

public sealed record EmailTemplatePreviewRequest(string TemplateKey, string Subject, string Body, string Footer, string PublicBaseUrl);
public sealed record EmailTemplatePreviewResult(string Subject, string Body);

using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignExecutionSubmissionResponse(string Message, ExecutionQueueItemDto? QueueItem, AccessChangeTaskDto? GovernedTask);

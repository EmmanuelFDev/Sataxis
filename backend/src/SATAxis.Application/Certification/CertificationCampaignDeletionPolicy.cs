using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationCampaignDeletionPolicy
{
    public static string? GetBlockReason(string status, string recurrenceStatus, bool hasActiveRun, bool hasActiveWork)
    {
        if (hasActiveRun || status == CertificationCampaignStatuses.Running)
            return "Finalizá o cancelá la ejecución activa antes de eliminar la campaña.";
        if (status == CertificationCampaignStatuses.Scheduled
            || recurrenceStatus is CertificationCampaignRecurrenceStatuses.Active or CertificationCampaignRecurrenceStatuses.Paused)
            return "Cancelá la programación o la recurrencia antes de eliminar la campaña.";
        if (hasActiveWork)
            return "La campaña tiene trabajos pendientes. Finalizalos o cancelalos antes de eliminarla.";
        return null;
    }
}

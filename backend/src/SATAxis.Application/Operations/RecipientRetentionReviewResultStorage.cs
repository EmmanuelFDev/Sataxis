using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

public static class RecipientRetentionReviewResultStorage
{
    public static string Write(RecipientRetentionReviewCheckpoint checkpoint, string json)
    {
        var result = JsonNode.Parse(checkpoint.Write(json))!.AsObject();
        result["status"] = checkpoint.PendingVerification > 0 ? "WaitingForVerification"
            : checkpoint.Retained + checkpoint.Failed > 0 ? "CompletedWithWarnings" : "Completed";
        result["reviewed"] = checkpoint.Reviewed; result["retired"] = checkpoint.Retired;
        result["retained"] = checkpoint.Retained; result["pendingVerification"] = checkpoint.PendingVerification;
        result["failed"] = checkpoint.Failed; result["omitted"] = checkpoint.Omitted;
        result["message"] = $"Revisados: {checkpoint.Reviewed}. Retirados: {checkpoint.Retired}. Conservados: {checkpoint.Retained}. Omitidos: {checkpoint.Omitted}. Fallidos: {checkpoint.Failed}. Pendientes de consulta: {checkpoint.PendingVerification}."
            + (checkpoint.PendingVerification > 0 ? " La enumeración terminó; el resultado del conjunto espera las consultas derivadas."
                : " Consultar los motivos de cada vínculo en los resultados. La Cuenta y su identidad externa se conservan.");
        return result.ToJsonString();
    }
}

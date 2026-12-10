namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Rechazo previo al envío, con código y mensaje operativo sin datos de conexión.</summary>
internal sealed class SapRoleWriteBlockedException(string code, string message) : InvalidOperationException(message)
{
    internal string Code { get; } = code;
}

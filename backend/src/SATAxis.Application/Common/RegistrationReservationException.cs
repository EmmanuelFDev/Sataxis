namespace SATAxis.Application.Common;

/// <summary>La reserva no se obtuvo; no autoriza repetir efectos externos ni un commit incierto.</summary>
public sealed class RegistrationReservationException(int sqlReturnCode, string resource, int attempts, long waitedMilliseconds,
    bool beforeBusiness = false)
    : Exception(sqlReturnCode switch
    {
        -1 => "Hay otra operación en curso. No se pudo registrar el cambio. Intente nuevamente en unos segundos.",
        -2 => "Se canceló la reserva para registrar el cambio.",
        -3 => "Se produjo un conflicto temporal al reservar el cambio. Intente nuevamente en unos segundos.",
        _ => "No se pudo preparar la reserva del cambio. Contacte al administrador con la correlación técnica."
    })
{
    public int SqlReturnCode { get; } = sqlReturnCode;
    public string Resource { get; } = resource;
    public int Attempts { get; } = attempts;
    public long WaitedMilliseconds { get; } = waitedMilliseconds;
    public bool BeforeBusiness { get; } = beforeBusiness;
    public bool CanRetry => SqlReturnCode is -1 or -3;
}

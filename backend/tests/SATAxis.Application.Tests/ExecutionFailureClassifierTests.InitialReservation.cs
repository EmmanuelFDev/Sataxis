using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionFailureClassifierTests
{
    [Theory]
    [InlineData(-1, true)]
    [InlineData(-3, true)]
    [InlineData(-2, false)]
    [InlineData(-999, false)]
    public void OnlyDeclaredInitialReservationFailuresAllowAutomaticRetry(int sqlCode, bool retryable)
    {
        var failure = new ExecutionFailureClassifier().Classify(new RegistrationReservationException(
            sqlCode, "Reserva de prueba", 3, 4800, beforeBusiness: true));
        Assert.Equal(retryable, failure.Retryable);
        if (retryable) Assert.Contains("todavía no comenzó", failure.UserAction);
        var guarded = new ExecutionFailureClassifier().Classify(new SataxisExecutionException(
            "ESCRITURA_INCIERTA", "Efecto externo por verificar", retryable: false,
            innerException: new RegistrationReservationException(sqlCode, "Reserva de prueba", 3, 4800, beforeBusiness: true)));
        Assert.False(guarded.Retryable); Assert.Equal("ESCRITURA_INCIERTA", guarded.ErrorCode);
    }
}

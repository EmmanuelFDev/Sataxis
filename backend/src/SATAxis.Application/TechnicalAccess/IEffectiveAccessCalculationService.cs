namespace SATAxis.Application.TechnicalAccess;

public interface IEffectiveAccessCalculationService
{
    Task<EffectiveAccessCalculation?> CalculateAsync(
        long personId,
        DateTimeOffset effectiveAt,
        CancellationToken cancellationToken = default
    );
}

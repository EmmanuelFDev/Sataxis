namespace SATAxis.Application.Agile;

/// <summary>Intervalo Agile con inicio incluido, fin excluido y límites abiertos cuando son nulos.</summary>
public readonly record struct AgileValidityPeriod(DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo)
{
    public bool HasOverlap => !ValidFrom.HasValue || !ValidTo.HasValue || ValidFrom.Value < ValidTo.Value;

    public bool Contains(DateTimeOffset instant)
        => (!ValidFrom.HasValue || ValidFrom.Value <= instant)
            && (!ValidTo.HasValue || instant < ValidTo.Value);

    public bool Covers(AgileValidityPeriod other)
        => (!ValidFrom.HasValue || other.ValidFrom.HasValue && ValidFrom <= other.ValidFrom)
            && (!ValidTo.HasValue || other.ValidTo.HasValue && ValidTo >= other.ValidTo);

    public AgileValidityPeriod Intersect(AgileValidityPeriod other)
    {
        var from = !ValidFrom.HasValue || other.ValidFrom > ValidFrom ? other.ValidFrom : ValidFrom;
        var to = !ValidTo.HasValue || other.ValidTo < ValidTo ? other.ValidTo : ValidTo;
        return new(from, to);
    }
}

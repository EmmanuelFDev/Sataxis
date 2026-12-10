using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

/// <summary>Historia y resultado físico del intento; el rollback no borra una escritura iniciada.</summary>
public sealed record AccessRetryEvidence(
    [property: JsonRequired] int Version,
    [property: JsonRequired] bool TransientFailure,
    [property: JsonRequired] bool ExternalMutationStarted,
    [property: JsonRequired] bool ExternalEffectPossible,
    [property: JsonRequired] bool? TransactionRolledBack)
{
    public bool IdempotentReplaySafe { get; init; }

    [JsonIgnore]
    public bool CanRepeatWithoutExternalResolution => Version == 1 && !ExternalEffectPossible
        && (!ExternalMutationStarted || TransactionRolledBack == true);

    [JsonIgnore]
    public bool CanReplaySafely => CanRepeatWithoutExternalResolution || IdempotentReplaySafe;

    public static AccessRetryEvidence BeforeDispatch(params (int Attempts, string Result)[] history)
    {
        var started = history.Any(row => AccessRemediationExecutionPolicy.HasPossibleExternalMutation(row.Attempts, row.Result));
        var possible = history.Any(row => AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(row.Attempts, row.Result));
        return new(1, false, started, possible, started && !possible ? true : null)
        {
            IdempotentReplaySafe = possible && started && history.All(row => AccessRemediationExecutionPolicy.CanReplaySafely(row.Attempts, row.Result))
        };
    }

    public static AccessRetryEvidence? Combine(IReadOnlyList<AccessImpactOperationDto> operations)
    {
        if (operations.Count == 0 || operations.Any(operation => operation.RetryEvidence is not { Version: 1 })) return null;
        var evidence = operations.Select(operation => operation.RetryEvidence!).ToArray();
        var failures = operations.Where(operation => !operation.Verified).ToArray();
        var started = evidence.Any(value => value.ExternalMutationStarted);
        var possible = evidence.Any(value => !value.CanRepeatWithoutExternalResolution);
        return new(1, failures.Length > 0 && failures.All(operation => operation.RetryEvidence!.TransientFailure),
            started, possible, started && !possible ? true : null)
        {
            IdempotentReplaySafe = started && evidence.Where(value => value.ExternalMutationStarted)
                .All(value => value.IdempotentReplaySafe)
        };
    }
}

namespace SATAxis.Application.Abstractions;

/// <summary>
/// Clasifica fallas técnicas sin acoplar Worker o API a EF Core/SQL Server.
/// La implementación pertenece a Infrastructure.
/// </summary>
public interface IExecutionFailureClassifier
{
    ExecutionFailureDescriptor Classify(
        Exception exception
    );
}

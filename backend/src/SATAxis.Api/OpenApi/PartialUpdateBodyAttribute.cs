using SATAxis.Application.Common;

namespace SATAxis.Api.OpenApi;

/// <summary>Declara el contrato que valida un servicio cuando el controlador recibe JSON.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PartialUpdateBodyAttribute(Type putType) : Attribute
{
    public Type PutType { get; } = typeof(PutRequest).IsAssignableFrom(putType)
        ? putType : throw new ArgumentException("El cuerpo PATCH debe indicar un contrato PUT válido.", nameof(putType));
}

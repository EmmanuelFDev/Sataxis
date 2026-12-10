namespace SATAxis.Application.Common;

/// <summary>Instrucción de la solicitud que no representa un campo del estado editable.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UpdateRequestMetadataAttribute : Attribute { }

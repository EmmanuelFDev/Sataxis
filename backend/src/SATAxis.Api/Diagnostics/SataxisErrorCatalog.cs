using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Common;
using SATAxis.Api.Security;

namespace SATAxis.Api.Diagnostics;

public static class SataxisErrorCatalog
{
    public static SataxisErrorInfo Resolve(
        HttpContext context,
        Exception exception,
        HttpStatusCode statusCode
    )
    {
        var module = ModuleFromPath(context.Request.Path.Value ?? string.Empty);

        if (exception is RegistrationReservationException reservation)
            return new SataxisErrorInfo(Code(module, 7, reservation.CanRetry ? "W" : "E"), module,
                reservation.CanRetry ? "W" : "E", reservation.Message, "No se obtuvo la reserva de registro",
                reservation.CanRetry ? HttpStatusCode.ServiceUnavailable
                    : reservation.SqlReturnCode == -2 ? HttpStatusCode.RequestTimeout : HttpStatusCode.InternalServerError,
                RetryAfterSeconds: reservation.CanRetry ? 1 : null);

        if (exception is ResourceVersionConflictException conflict)
            return new SataxisErrorInfo(Code(module, 4, "E"), module, "E",
                NormalizeMessage(SensitiveDataRedactor.Redact(conflict.Message)),
                "Conflicto de estado al guardar", HttpStatusCode.Conflict, ConflictCause: conflict.ConflictCause);

        // Igual que los demás errores del proveedor, se clasifica sin una dependencia de persistencia en la API.
        if (HasExceptionType(exception, "DbUpdateConcurrencyException"))
        {
            return new SataxisErrorInfo(
                Code(module, 4, "E"),
                module,
                "E",
                "El registro cambió desde su lectura. Recargue los datos y revise la edición antes de guardar.",
                "Conflicto de concurrencia al guardar",
                HttpStatusCode.Conflict, ConflictCause: "StaleVersion");
        }

        if (exception is DynamicEntityQueryException dynamicQueryException)
        {
            return new SataxisErrorInfo(
                dynamicQueryException.Code,
                module,
                "E",
                NormalizeMessage(dynamicQueryException.Message),
                "Error de contrato de consulta dinámica",
                (HttpStatusCode)dynamicQueryException.StatusCode,
                dynamicQueryException.Field);
        }

        if (exception is ValidationException validationException)
        {
            return new SataxisErrorInfo(
                Code(module, 3, "E"), module, "E",
                NormalizeMessage(SensitiveDataRedactor.Redact(validationException.Message)),
                "Datos de entrada inválidos", HttpStatusCode.BadRequest);
        }

        if (exception is ArgumentException)
        {
            return new SataxisErrorInfo(
                Code(module, 3, "E"), module, "E",
                "La solicitud contiene datos inválidos. Revise los valores ingresados.",
                "Datos de entrada inválidos", HttpStatusCode.BadRequest);
        }

        if (exception is InvalidOperationException ioe)
        {
            var message = NormalizeMessage(ioe.Message);
            return new SataxisErrorInfo(
                Code(module, 3, "E"),
                module,
                "E",
                message,
                "Invalid operation",
                statusCode);
        }

        if (exception is UnauthorizedAccessException)
        {
            if (statusCode == HttpStatusCode.Forbidden && !string.Equals(
                    context.Request.Path.Value?.TrimEnd('/'), "/api/auth/login", StringComparison.OrdinalIgnoreCase))
                return new SataxisErrorInfo("AUTHORIZATION_DENIED", module, "E",
                    "No tenés permiso para realizar esta acción.", "Acceso denegado", statusCode);

            return new SataxisErrorInfo(
                Code(module, 1, "E"),
                module,
                "E",
                "Usuario o clave incorrectos, o usuario bloqueado.",
                "Inicio de sesión rechazado",
                statusCode);
        }

        if (exception.GetType().Name is "DbUpdateException" or "SqlException" or "DbException")
        {
            return new SataxisErrorInfo(
                Code(module, 2, "E"),
                module,
                "E",
                "No se pudo guardar o actualizar la informacion. Contacte al administrador con el codigo de error y la correlacion tecnica.",
                "Database error",
                HttpStatusCode.InternalServerError);
        }

        return new SataxisErrorInfo(
            Code(module, 1, "C"),
            module,
            "C",
            "Error interno del servidor. Contacte al administrador con el codigo de error y la correlacion tecnica.",
            "Unhandled error",
            HttpStatusCode.InternalServerError);
    }

    private static bool HasExceptionType(Exception exception, string typeName)
    {
        for (var type = exception.GetType(); type is not null; type = type.BaseType)
            if (type.Name == typeName) return true;
        return false;
    }

    public static string ModuleFromPath(
        string path
    )
    {
        var p = path.ToLowerInvariant();
        if (p.Contains("/api/auth"))
        {
            return "AUT";
        }
        if (p.Contains("/api/dashboard"))
        {
            return "TBL";
        }
        if (p.Contains("/api/persons") || p.Contains("/api/accounts") || p.Contains("/api/identity") || p.Contains("/api/identities"))
        {
            return "IAM";
        }
        if (p.Contains("/api/organizationunits") || p.Contains("/api/companies") || p.Contains("/api/areas") || p.Contains("/api/departments") || p.Contains("/api/positions") || p.Contains("/api/costcenters"))
        {
            return "ORG";
        }
        if (p.Contains("/api/certification") || p.Contains("/api/accessdeviations") || p.Contains("/api/sod"))
        {
            return "CRT";
        }
        if (p.Contains("/api/accessremediation") || p.Contains("/api/accesspolicyexceptions"))
        {
            return "RMD";
        }
        if (p.Contains("/api/matrix") || p.Contains("/api/matrices") || p.Contains("/api/securitymatrices"))
        {
            return "MTX";
        }
        if (p.Contains("/api/connectors") || p.Contains("/api/connector"))
        {
            return "CON";
        }
        if (p.Contains("/api/reports") || p.Contains("/api/report"))
        {
            return "RPT";
        }
        if (p.Contains("/api/audit"))
        {
            return "AUD";
        }
        if (p.Contains("/api/scheduled"))
        {
            return "JOB";
        }
        if (p.Contains("/api/configuration") || p.Contains("/api/sysusers") || p.Contains("/api/sysroles") || p.Contains("/api/sataxis"))
        {
            return "CFG";
        }
        return "SYS";
    }

    public static string Code(
        string module,
        int number,
        string severity
    )
    {
        return $"{module}{number:0000000}{severity}";
    }

    private static string NormalizeMessage(
        string? message
    )
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "No se pudo completar la operacion solicitada. Contacte al administrador con el codigo de error y la correlacion tecnica.";
        }

        var normalized = message
            .Trim()
            .Normalize(NormalizationForm.FormC)
            .Where(ch => !char.IsControl(ch))
            .ToArray();
        return new string(normalized).Trim();
    }
}

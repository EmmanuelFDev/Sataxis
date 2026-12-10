using SATAxis.Application.Common;
using SATAxis.Application.Notifications;

namespace SATAxis.Api.Diagnostics;

public static class GovernedConflict
{
    public static async Task<object> ResponseAsync(HttpContext? context, ResourceVersionConflictException conflict) => new
    {
        error = conflict.Message,
        conflictCause = conflict.ConflictCause,
        blockingOperation = await VisibleAsync(context, conflict)
    };

    // La transacción del cambio puede haber fallado. Consultar los permisos
    // vigentes en otro contexto, con la misma regla de lectura que la ficha.
    public static async Task<object?> VisibleAsync(HttpContext? context, ResourceVersionConflictException? conflict)
    {
        if (context?.User.Identity?.IsAuthenticated != true || conflict?.Blocker is not { } blocker
            || blocker.Id == Guid.Empty || blocker.Kind is not ("model" or "access")) return null;
        try
        {
            await using var scope = context.RequestServices.CreateAsyncScope();
            var center = scope.ServiceProvider.GetRequiredService<IUserNotificationCenterService>();
            if (!await center.CanConsultAccessChangesAsync(context.RequestAborted)) return null;
            return new { id = blocker.Id, kind = blocker.Kind, phase = blocker.Phase };
        }
        catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            // Un error consultando el permiso no puede revelar la ficha ni reemplazar el 409.
            return null;
        }
    }
}

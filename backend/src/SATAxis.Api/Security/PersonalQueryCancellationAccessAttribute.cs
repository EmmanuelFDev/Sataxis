using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Api.Middleware;

namespace SATAxis.Api.Security;

/// <summary>Permite cancelar únicamente lecturas de la sesión autenticada; el registro valida su titularidad.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class PersonalQueryCancellationAccessAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (QueryCancellationRegistry.Owner(context.HttpContext.User) is null)
            context.Result = new ChallengeResult();
    }
}

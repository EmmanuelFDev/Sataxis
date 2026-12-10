using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

internal static class OperationResultControllerExtensions
{
    internal static ActionResult<TValue> ToOkOrErrorActionResult<TValue>(
        this ControllerBase controller,
        OperationResult<TValue> result
    )
    {
        return result.Status switch
        {
            OperationStatus.Success => controller.Ok(result.Value),
            OperationStatus.NotFound => controller.NotFound(),
            OperationStatus.Conflict => controller.Conflict(new { error = result.Error }),
            OperationStatus.ValidationError => controller.BadRequest(
                new
                {
                    error = result.Error
                }
            ),
            _ => controller.StatusCode(StatusCodes.Status500InternalServerError)
        };
    }
}

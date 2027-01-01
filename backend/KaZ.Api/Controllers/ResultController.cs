using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

/// <summary>Induk controller yang service-nya menjawab dengan ServiceResult.</summary>
public abstract class ResultController : ControllerBase
{
    protected ActionResult<T> ToResult<T>(ServiceResult<T> result) where T : class =>
        result.Value is { } value ? value : Problem(result.Error, statusCode: result.StatusCode);
}

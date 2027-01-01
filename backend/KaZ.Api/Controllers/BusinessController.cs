using KaZ.Api.Contracts;
using KaZ.Api.Data;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Controllers;

/// <summary>Membuat usaha nyata, masuk dengan kode akses, mengubah target, dan menghapus usaha sendiri.</summary>
[ApiController]
[Route("api/business")]
public class BusinessController(BusinessService service, GoalService goals, FailedLoginLimit failedLogins, IOptions<BusinessOptions> options) : ControllerBase
{
    [HttpGet("options")]
    [AllowAnonymous]
    public BusinessOptionsResponse GetOptions() => new(options.Value.IsCreationOpen);

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(SessionRateLimit.NewBusinessPolicy)]
    public async Task<ActionResult<NewBusinessResponse>> Create(CreateBusinessRequest request, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } created ? created : Problem(result.Error, statusCode: result.StatusCode);
    }

    [HttpPost("session")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var address = SessionRateLimit.KeyOf(HttpContext.Connection.RemoteIpAddress);
        if (failedLogins.TryReserve(address) is { } wait)
        {
            Response.Headers.RetryAfter = $"{Math.Ceiling(wait.TotalSeconds):0}";
            return Problem(
                $"Terlalu banyak kode salah dari jaringan ini. Coba lagi {Math.Max(1, Math.Ceiling(wait.TotalMinutes)):0} menit lagi.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }
        if (await service.FindByCodeAsync(request.Code, cancellationToken) is not { } businessId)
            return Problem("Kode tidak cocok. Periksa lagi kodenya.", statusCode: StatusCodes.Status401Unauthorized);
        failedLogins.Release(address);
        return SignIn(TokenCurrentBusiness.PrincipalFor(businessId), BearerTokenDefaults.AuthenticationScheme);
    }

    [HttpGet]
    public async Task<ActionResult<BusinessStatusResponse>> GetStatus(CancellationToken cancellationToken) =>
        await goals.GetStatusAsync(cancellationToken) is { } status ? status : NotFound();

    [HttpPut("goal")]
    public async Task<ActionResult<CreatedResponse>> SetGoal(GoalRequest request, CancellationToken cancellationToken)
    {
        var result = await goals.SetGoalAsync(request, cancellationToken);
        return result.Value is { } saved ? saved : Problem(result.Error, statusCode: result.StatusCode);
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(DeleteBusinessRequest request, CancellationToken cancellationToken)
    {
        var (error, statusCode) = await service.DeleteAsync(request.Name, cancellationToken);
        return error is null ? NoContent() : Problem(error, statusCode: statusCode);
    }
}

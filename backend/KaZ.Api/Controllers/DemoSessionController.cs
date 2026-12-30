using System.Security.Claims;
using KaZ.Api.Data;
using KaZ.Api.Services;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Controllers;

/// <summary>Membuat usaha demo baru untuk satu pengunjung, lalu memberi token yang hanya berlaku untuk usaha itu.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/demo-session")]
public class DemoSessionController(AppDbContext db, IOptions<DemoOptions> options) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(SessionRateLimit.Policy)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var businessId = await DemoData.CreateSessionAsync(db, options.Value.SessionLifetime, cancellationToken);
        var identity = new ClaimsIdentity(
            [new Claim(TokenCurrentBusiness.ClaimType, businessId.ToString())], BearerTokenDefaults.AuthenticationScheme);
        return SignIn(new ClaimsPrincipal(identity), BearerTokenDefaults.AuthenticationScheme);
    }
}

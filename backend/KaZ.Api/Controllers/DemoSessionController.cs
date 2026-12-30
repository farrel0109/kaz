using System.Security.Claims;
using KaZ.Api.Data;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

/// <summary>Membuat usaha demo baru untuk satu pengunjung, lalu memberi token yang hanya berlaku untuk usaha itu.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/demo-session")]
public class DemoSessionController(AppDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var businessId = await DemoData.CreateSessionAsync(db, cancellationToken);
        var identity = new ClaimsIdentity(
            [new Claim(TokenCurrentBusiness.ClaimType, businessId.ToString())], BearerTokenDefaults.AuthenticationScheme);
        return SignIn(new ClaimsPrincipal(identity), BearerTokenDefaults.AuthenticationScheme);
    }
}

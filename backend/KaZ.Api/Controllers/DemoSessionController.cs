using System.Security.Claims;
using KaZ.Api.Data;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KaZ.Api.Controllers;

/// <summary>Token untuk usaha demo lokal. Hanya aktif di Development, sampai sesi demo per pengunjung dibuat.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/demo-session")]
public class DemoSessionController(IHostEnvironment environment) : ControllerBase
{
    [HttpPost]
    public IActionResult Create()
    {
        if (!environment.IsDevelopment()) return NotFound();

        var identity = new ClaimsIdentity(
            [new Claim(TokenCurrentBusiness.ClaimType, DemoData.LocalBusinessId.ToString())],
            BearerTokenDefaults.AuthenticationScheme);
        return SignIn(new ClaimsPrincipal(identity), BearerTokenDefaults.AuthenticationScheme);
    }
}

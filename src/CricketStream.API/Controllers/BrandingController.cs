using CricketStream.Application.Features.Branding;
using CricketStream.Contracts.Graphics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CricketStream.API.Controllers;

[Route("api/branding"), Authorize(Roles = Roles.Graphics)]
public class BrandingController : ApiControllerBase {
    private readonly IBrandingService _branding;
    public BrandingController(IBrandingService branding) { _branding = branding; }

    [HttpGet]
    public async Task<IActionResult> Get() => Ok(await _branding.GetAsync());

    [HttpPut]
    public async Task<IActionResult> Set(ChannelBrandingDto request) => From(await _branding.SetAsync(request));
}

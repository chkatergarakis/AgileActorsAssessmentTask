using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Features.Auth;

/// <summary>
/// The one public endpoint: exchanges configured credentials for a JWT bearer token. Every other
/// <c>/api/*</c> endpoint requires the token this issues (ADR-0010).
/// </summary>
[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public sealed class AuthController : ControllerBase
{
    private readonly ITokenService _tokenService;

    public AuthController(ITokenService tokenService) => _tokenService = tokenService;

    /// <summary><c>POST /api/auth/token</c> — issue a signed JWT for a valid username/password.</summary>
    [HttpPost("token")]
    [ProducesResponseType(typeof(TokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<TokenResponse> Token([FromBody] TokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest("The 'username' and 'password' fields are required.");
        }

        var token = _tokenService.Authenticate(request.Username, request.Password);
        if (token is null)
        {
            // Deliberately generic: never reveal whether the username or the password was wrong.
            return Unauthorized("Invalid username or password.");
        }

        return Ok(token);
    }
}

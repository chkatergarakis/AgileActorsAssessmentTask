using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Features.Auth;

/// <summary>Credentials posted to <c>POST /api/auth/token</c> in exchange for a JWT bearer token.</summary>
public sealed class TokenRequest
{
    [Required]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;
}

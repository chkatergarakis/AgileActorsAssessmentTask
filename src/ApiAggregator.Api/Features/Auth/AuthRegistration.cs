using System.Text;
using ApiAggregator.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ApiAggregator.Api.Features.Auth;

/// <summary>
/// Registers JWT bearer authentication (committed scope; ADR-0010), owned by the Auth slice: the
/// token service, the bearer scheme, and validation parameters built from the single validated
/// <see cref="JwtOptions"/>. The three <c>/api/*</c> data endpoints carry <c>[Authorize]</c>;
/// <c>POST /api/auth/token</c> is the one public issuer. Validation is stateless (signature +
/// issuer/audience/lifetime on every request). A missing signing key, a key too short for HS256, or
/// an empty user list fails startup (traceability row 13).
/// </summary>
public static class AuthRegistration
{
    public static IServiceCollection AddJwtAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<ITokenService, TokenService>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        // Build the validation parameters from the same validated JwtOptions (single source of truth),
        // not a second config read. ClockSkew is tightened from the 5-minute default so expiry is meaningful.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });
        services.AddAuthorization();

        return services;
    }
}

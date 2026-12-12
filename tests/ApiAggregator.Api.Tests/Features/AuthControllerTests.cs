using ApiAggregator.Api.Features.Auth;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Tests.Features;

public sealed class AuthControllerTests
{
    private sealed class StubTokenService : ITokenService
    {
        private readonly TokenResponse? _result;

        public StubTokenService(TokenResponse? result) => _result = result;

        public int Calls { get; private set; }

        public TokenResponse? Authenticate(string username, string password)
        {
            Calls++;
            return _result;
        }
    }

    [Fact]
    public void Valid_credentials_return_200_with_the_token()
    {
        var token = new TokenResponse { AccessToken = "jwt", ExpiresIn = 3600 };
        var controller = new AuthController(new StubTokenService(token));

        var result = controller.Token(new TokenRequest { Username = "u", Password = "p" });

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(token, ok.Value);
    }

    [Fact]
    public void Invalid_credentials_return_401()
    {
        var controller = new AuthController(new StubTokenService(null));

        var result = controller.Token(new TokenRequest { Username = "u", Password = "bad" });

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Theory]
    [InlineData("", "p")]
    [InlineData("u", "")]
    [InlineData("  ", "p")]
    public void Missing_fields_return_400_without_calling_the_service(string username, string password)
    {
        var service = new StubTokenService(null);
        var controller = new AuthController(service);

        var result = controller.Token(new TokenRequest { Username = username, Password = password });

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(0, service.Calls);   // short-circuited before authentication
    }
}

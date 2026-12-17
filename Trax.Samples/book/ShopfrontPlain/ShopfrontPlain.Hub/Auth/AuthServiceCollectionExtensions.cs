using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace ShopfrontPlain.Auth;

public static class AuthServiceCollectionExtensions
{
    // Bearer tokens: in Development the ones DevJwt mints, anywhere else an identity provider's,
    // named by Auth:Authority and Auth:Audience. A caller is the token's sub, in the token's roles.
    public static IServiceCollection AddShopAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        bool development
    )
    {
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters.NameClaimType = "sub";
                jwt.TokenValidationParameters.RoleClaimType = "role";
                if (development)
                {
                    jwt.TokenValidationParameters.ValidIssuer = DevJwt.Issuer;
                    jwt.TokenValidationParameters.ValidAudience = DevJwt.Audience;
                    jwt.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(
                        DevJwt.Key.ToArray()
                    );
                    jwt.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];
                    return;
                }
                jwt.Authority =
                    configuration["Auth:Authority"]
                    ?? throw new InvalidOperationException("Auth:Authority is not set.");
                jwt.Audience =
                    configuration["Auth:Audience"]
                    ?? throw new InvalidOperationException("Auth:Audience is not set.");
            });
        return services;
    }
}

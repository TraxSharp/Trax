using Trax.Api.Auth;
using Trax.Api.Auth.Jwt;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Tests.Hub;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;

var builder = WebApplication.CreateBuilder(args);

if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("The tests' hub runs in Development only.");

builder.Services.AddTraxJwtAuth(jwt =>
    jwt.UseSymmetricKey(HubTokens.Issuer, HubTokens.Audience, HubTokens.Key)
);
builder.Services.AddAuthorization();
builder.Services.AddTraxPrincipalAccessor();
builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UseInMemory()).AddMediator(typeof(HubTokens).Assembly)
);
builder.Services.AddTraxGraphQL(graphql => graphql);

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
await app.RunAsync().ConfigureAwait(false);

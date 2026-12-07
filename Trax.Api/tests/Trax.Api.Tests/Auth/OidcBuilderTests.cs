using AwesomeAssertions;
using Trax.Api.Auth.Oidc;

namespace Trax.Api.Tests.Auth;

[TestFixture]
public class OidcBuilderTests
{
    [Test]
    public void Validate_MissingAuthority_Throws()
    {
        var builder = new OidcBuilder();

        var act = () => builder.Validate();

        act.Should().Throw<InvalidOperationException>().WithMessage("*UseAuthority*clientId*");
    }

    [Test]
    public void UseAuthority_EmptyClientId_Throws()
    {
        var builder = new OidcBuilder();

        var act = () => builder.UseAuthority("https://id.example.com", "");

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void AddScope_DefaultsIncludeOpenIdAndProfile()
    {
        var builder = new OidcBuilder();

        builder.Scopes.Should().Contain(new[] { "openid", "profile" });
    }

    [Test]
    public void AddScope_Dedupes()
    {
        var builder = new OidcBuilder();

        builder.AddScope("email");
        builder.AddScope("email");

        builder
            .Scopes.Count(s => string.Equals(s, "email", StringComparison.Ordinal))
            .Should()
            .Be(1);
    }

    [Test]
    public void AddScope_AppendsNewScopes()
    {
        var builder = new OidcBuilder();

        builder.AddScope("email");
        builder.AddScope("offline_access");

        builder.Scopes.Should().Contain("email").And.Contain("offline_access");
    }

    [Test]
    public void WithCallbackPath_Empty_Throws()
    {
        var builder = new OidcBuilder();

        var act = () => builder.WithCallbackPath("");

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void Validate_WithValidConfig_Succeeds()
    {
        var builder = new OidcBuilder();

        builder.UseAuthority("https://id.example.com", "my-client");

        builder.Invoking(b => b.Validate()).Should().NotThrow();
    }

    [Test]
    public void AllowHttpMetadata_TogglesFlag()
    {
        var builder = new OidcBuilder();

        builder.RequireHttpsMetadata.Should().BeTrue();
        builder.AllowHttpMetadata();

        builder.RequireHttpsMetadata.Should().BeFalse();
    }

    [Test]
    public void WithClientSecret_Persists()
    {
        var builder = new OidcBuilder();

        builder.WithClientSecret("shh");

        builder.ClientSecret.Should().Be("shh");
    }

    [Test]
    public void SaveTokens_IsOffUntilSaveTokensInSession_AndDoNotSaveTokensTurnsItBackOff()
    {
        var builder = new OidcBuilder();

        builder.SaveTokens.Should().BeFalse();
        builder.SaveTokensInSession();
        builder.SaveTokens.Should().BeTrue();
        builder.DoNotSaveTokens();

        builder.SaveTokens.Should().BeFalse();
    }

    [Test]
    public void WithMaxSessionLifetime_SetsTheLifetime_AndRefusesOneThatIsNotPositive()
    {
        var builder = new OidcBuilder();
        builder.MaxSessionLifetime.Should().Be(OidcDefaults.MaxSessionLifetime);

        builder.WithMaxSessionLifetime(TimeSpan.FromHours(2));
        builder.MaxSessionLifetime.Should().Be(TimeSpan.FromHours(2));

        var act = () => builder.WithMaxSessionLifetime(TimeSpan.Zero);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}

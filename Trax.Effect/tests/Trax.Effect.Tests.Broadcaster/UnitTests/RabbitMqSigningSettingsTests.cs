using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Broadcaster.RabbitMQ;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Extensions;
using Trax.Effect.Services.EffectRegistry;

namespace Trax.Effect.Tests.Broadcaster.UnitTests;

/// <summary>
/// <c>UseRabbitMq(configuration)</c> reads the signing key, the previous keys and the transport
/// opt-out from configuration, refuses to register without a key, and a host outside Development
/// does not start with a key published as a demo.
/// </summary>
[TestFixture]
public class RabbitMqSigningSettingsTests
{
    private static readonly string Key = Convert.ToBase64String(TestBroadcastKey.Value);

    private static readonly byte[] DemoKey = Encoding.UTF8.GetBytes(
        "shop-broadcast-key-do-not-use-in-production"
    );

    private static ServiceProvider Register(
        IConfiguration configuration,
        Action<RabbitMqBroadcasterOptions>? configure = null,
        string? environment = null
    )
    {
        var services = new ServiceCollection();
        if (environment is not null)
            services.AddSingleton<IHostEnvironment>(new Environment(environment));
        new TraxBuilder(services, new EffectRegistry()).AddEffects(effects =>
            effects.UseBroadcaster(b => b.UseRabbitMq(configuration, configure))
        );
        return services.BuildServiceProvider();
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                values
                    .Select(v => KeyValuePair.Create(v.Key, (string?)v.Value))
                    .Append(
                        KeyValuePair.Create(
                            "ConnectionStrings:RabbitMq",
                            (string?)"amqp://localhost"
                        )
                    )
            )
            .Build();

    [Test]
    public void The_keys_and_the_transport_opt_out_are_read_from_configuration()
    {
        var previous = Convert.ToBase64String(TestBroadcastKey.Value.Reverse().ToArray());
        using var services = Register(
            Configuration(
                ("RabbitMq:SigningKey", Key),
                ("RabbitMq:PreviousSigningKeys:0", previous),
                ("RabbitMq:AllowInsecureTransport", "true")
            )
        );

        var options = services.GetRequiredService<RabbitMqBroadcasterOptions>();

        options.SigningKey.Should().Equal(TestBroadcastKey.Value);
        options
            .PreviousSigningKeys.Should()
            .ContainSingle()
            .Which.Should()
            .Equal(Convert.FromBase64String(previous));
        options.AllowInsecureTransport.Should().BeTrue();
    }

    [TestCase("yes")]
    [TestCase("1")]
    [TestCase("")]
    public void Anything_but_true_keeps_plain_amqp_refused(string value)
    {
        using var services = Register(
            Configuration(("RabbitMq:SigningKey", Key), ("RabbitMq:AllowInsecureTransport", value))
        );

        services
            .GetRequiredService<RabbitMqBroadcasterOptions>()
            .AllowInsecureTransport.Should()
            .BeFalse();
    }

    [Test]
    public void No_key_in_configuration_is_refused_by_name()
    {
        var act = () => Register(Configuration());

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("*found no signing key*RabbitMq:SigningKey*");
    }

    [Test]
    public void A_key_the_callback_sets_still_counts()
    {
        using var services = Register(Configuration(), o => o.SigningKey = TestBroadcastKey.Value);

        services
            .GetRequiredService<RabbitMqBroadcasterOptions>()
            .SigningKey.Should()
            .Equal(TestBroadcastKey.Value);
    }

    [Test]
    public void A_key_that_is_not_base64_is_refused_without_repeating_it()
    {
        var act = () => Register(Configuration(("RabbitMq:SigningKey", "not*base64*secret")));

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("RabbitMq:SigningKey is not base64*")
            .Which.Message.Should()
            .NotContain("secret");
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    [TestCase(null)]
    public async Task A_demo_key_outside_Development_stops_the_host(string? environment)
    {
        await using var services = Register(
            Configuration(("RabbitMq:SigningKey", Convert.ToBase64String(DemoKey))),
            environment: environment
        );

        var act = async () => await Start(services).ConfigureAwait(false);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*do-not-use-in-production*only in Development*");
    }

    [Test]
    public async Task A_demo_previous_key_outside_Development_stops_the_host()
    {
        await using var services = Register(
            Configuration(
                ("RabbitMq:SigningKey", Key),
                ("RabbitMq:PreviousSigningKeys:0", Convert.ToBase64String(DemoKey))
            ),
            environment: "Production"
        );

        var act = async () => await Start(services).ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Test]
    public async Task A_demo_key_starts_in_Development()
    {
        await using var services = Register(
            Configuration(),
            o => o.SigningKey = DemoKey,
            "Development"
        );

        var act = async () => await Start(services).ConfigureAwait(false);

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task A_key_of_its_own_starts_anywhere()
    {
        await using var services = Register(
            Configuration(("RabbitMq:SigningKey", Key)),
            environment: "Production"
        );

        var act = async () => await Start(services).ConfigureAwait(false);

        await act.Should().NotThrowAsync();
    }

    // Runs the startup step of every lifecycle-aware hosted service the broadcaster registered,
    // as the host does before anything starts.
    private static async Task Start(IServiceProvider services)
    {
        foreach (
            var hosted in services.GetServices<IHostedService>().OfType<IHostedLifecycleService>()
        )
            await hosted.StartingAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

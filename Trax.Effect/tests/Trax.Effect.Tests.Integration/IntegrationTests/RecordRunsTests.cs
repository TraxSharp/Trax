using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Logging.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;

namespace Trax.Effect.Tests.Integration.IntegrationTests;

/// <summary>
/// <c>RecordRuns</c> registers what the five recording calls register, with junction data off
/// unless asked for.
/// </summary>
[TestFixture]
public class RecordRunsTests
{
    [Test]
    public void RecordRuns_registers_what_the_five_calls_do()
    {
        var bundled = Registrations(effects => effects.RecordRuns());
        var byHand = Registrations(effects =>
            effects
                .SaveTrainParameters()
                .AddJunctionLogger()
                .AddJunctionProgress()
                .AddDecisionRecording()
                .AddJunctionEvents()
        );

        bundled.Should().Equal(byHand);
    }

    [Test]
    public void Junction_data_is_recorded_only_when_asked_for()
    {
        Registrations(effects => effects.RecordRuns(junctionData: true))
            .Should()
            .Equal(
                Registrations(effects =>
                    effects
                        .SaveTrainParameters()
                        .AddJunctionLogger(serializeJunctionData: true)
                        .AddJunctionProgress()
                        .AddDecisionRecording()
                        .AddJunctionEvents()
                )
            );
        Registrations(effects => effects.RecordRuns())
            .Should()
            .NotEqual(
                Registrations(effects =>
                    effects
                        .SaveTrainParameters()
                        .AddJunctionLogger(serializeJunctionData: true)
                        .AddJunctionProgress()
                        .AddDecisionRecording()
                        .AddJunctionEvents()
                )
            );
    }

    // Each registration as its service, implementation and lifetime, plus the junction logger's
    // setting, which the builder holds rather than a registration.
    private static List<string> Registrations(
        Func<TraxEffectBuilderWithData, TraxEffectBuilderWithData> record
    )
    {
        var services = new ServiceCollection();
        var serialized = false;
        services.AddTrax(trax =>
            trax.AddEffects(effects =>
            {
                var recorded = record(effects.UseInMemory());
                serialized = recorded.SerializeJunctionData;
                return recorded;
            })
        );
        return services
            .Select(d =>
                $"{d.ServiceType.FullName} {d.Lifetime} "
                + (
                    d.ImplementationType?.FullName
                    ?? d.ImplementationInstance?.GetType().FullName
                    ?? "factory"
                )
            )
            .Append($"serialize junction data: {serialized}")
            .ToList();
    }
}

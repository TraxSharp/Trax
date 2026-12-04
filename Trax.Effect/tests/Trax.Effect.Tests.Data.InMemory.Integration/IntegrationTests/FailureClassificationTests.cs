using System.Globalization;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Services.FailureClassifier;
using Trax.Effect.Services.ServiceTrain;
using Trax.Effect.Tests.Data.InMemory.Integration.Fixtures;

namespace Trax.Effect.Tests.Data.InMemory.Integration.IntegrationTests;

/// <summary>
/// A failed run records what kind of failure it was, so a consumer can decide between retrying,
/// rebuilding against current state, and giving up without matching exception messages at every
/// call site.
///
/// <para>
/// Classification happens where the failure happens, holding the real exception. These tests pin
/// that, because a future change that starts wrapping exceptions would otherwise quietly turn every
/// classification into <c>Unclassified</c> rather than failing.
/// </para>
///
/// <para>Enforces Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md")]
public class FailureClassificationTests : TestSetup
{
    private static readonly ConfigurableClassifier Classifier = new();

    public override ServiceProvider ConfigureServices(IServiceCollection services) =>
        services
            .AddSingleton<IFailureClassifier>(Classifier)
            .AddScopedTraxRoute<IClassifiedFailingTrain, ClassifiedFailingTrain>()
            .AddScopedTraxRoute<IClassifiedCancellingTrain, ClassifiedCancellingTrain>()
            .AddScopedTraxRoute<IClassifiedPassingTrain, ClassifiedPassingTrain>()
            .AddScopedTraxRoute<IOutsideJunctionTrain, OutsideJunctionTrain>()
            .AddScopedTraxRoute<ICarriedClassTrain, CarriedClassTrain>()
            .AddScopedTraxRoute<IRemoteUnclassifiedTrain, RemoteUnclassifiedTrain>()
            .AddScopedTraxRoute<IUndefinedClassInMessageTrain, UndefinedClassInMessageTrain>()
            .AddScopedTraxRoute<IClassInPlainMessageTrain, ClassInPlainMessageTrain>()
            .AddScopedTraxRoute<IDerivedRecordShapedTrain, DerivedRecordShapedTrain>()
            .AddScopedTraxRoute<IRecordShapedMessageTrain, RecordShapedMessageTrain>()
            .BuildServiceProvider();

    [SetUp]
    public void ResetClassifier() => Classifier.Reset();

    [Test]
    public async Task A_classified_failure_records_the_classification()
    {
        Classifier.Result = FailureClass.Conflict;
        var train = Resolve();

        await Run(train);

        train.SeenClass.Should().Be(FailureClass.Conflict);
    }

    [Test]
    public async Task A_classifier_returning_null_leaves_the_failure_unclassified()
    {
        Classifier.Result = null;
        var train = Resolve();

        await Run(train);

        train.SeenClass.Should().Be(FailureClass.Unclassified);
    }

    [Test]
    public async Task A_classifier_returning_a_value_outside_the_enum_records_unclassified()
    {
        // A classifier is consumer code, so it can return any value the enum's underlying type
        // holds. An undefined one reaches the provider as an enum it cannot map: on Postgres the
        // write throws inside SaveOutcome, the row stays InProgress, and the reaper records Failed
        // an hour later. The remote wire already normalises this; the classifier path did not.
        Classifier.Result = (FailureClass)42;
        var train = Resolve();

        await Run(train);

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Unclassified,
                "an undefined class is normalised rather than carried to a write that cannot "
                    + "store it, matching RemoteRunJson.TolerantFailureClassConverter"
            );
    }

    [Test]
    public async Task The_classifier_sees_the_original_exception_type()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = Resolve();

        await Run(train);

        Classifier
            .Seen.Should()
            .BeOfType<BespokeFailureException>(
                "junctions enrich the exception and return it rather than wrapping it, which is "
                    + "what lets a classifier type-check instead of parsing a message"
            );
    }

    [Test]
    public async Task A_classifier_that_throws_does_not_mask_the_original_failure()
    {
        Classifier.Throws = true;
        var train = Resolve();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);

        await act.Should()
            .ThrowAsync<BespokeFailureException>(
                "the train's failure is what surfaces, not the classifier's"
            );
        train
            .SeenClass.Should()
            .Be(
                FailureClass.Unclassified,
                "a classifier that fails leaves the failure unclassified"
            );
    }

    [Test]
    public async Task A_cancelled_run_is_not_classified()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (ClassifiedCancellingTrain)
            Scope.ServiceProvider.GetRequiredService<IClassifiedCancellingTrain>();

        // A cancellation is recorded as one only when something asked for it; an
        // OperationCanceledException nothing asked for is a transient failure.
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = async () => await train.Run(Unit.Default, cts.Token).ConfigureAwait(false);
        await act.Should().ThrowAsync<Exception>();

        Classifier
            .Seen.Should()
            .BeNull("a requested cancellation is not a failure, so there is nothing to classify");
    }

    [Test]
    public async Task A_successful_run_is_not_classified()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (ClassifiedPassingTrain)
            Scope.ServiceProvider.GetRequiredService<IClassifiedPassingTrain>();

        await train.Run(Unit.Default, CancellationToken.None);

        Classifier.Seen.Should().BeNull();
    }

    [Test]
    public async Task The_classification_is_written_onto_the_exception_data()
    {
        Classifier.Result = FailureClass.Transient;
        var train = Resolve();

        await Run(train);

        train
            .SeenOnExceptionData.Should()
            .Be(
                FailureClass.Transient,
                "the class rides on the exception data so a remotely-executed run can carry it home"
            );
    }

    [Test]
    public async Task A_failure_raised_outside_any_junction_is_classified()
    {
        Classifier.Result = FailureClass.Conflict;
        var train = (OutsideJunctionTrain)
            Scope.ServiceProvider.GetRequiredService<IOutsideJunctionTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<BespokeFailureException>();

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Conflict,
                "a failure with no junction context carries no exception data to write the class "
                    + "onto, so the class is recorded on the run directly"
            );
        train
            .SeenOnExceptionData.Should()
            .Be(
                FailureClass.Conflict,
                "the class has to ride on the exception too, or a remote worker cannot report it"
            );
    }

    [Test]
    public async Task A_class_the_failure_already_carries_wins_over_the_classifier()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (CarriedClassTrain)
            Scope.ServiceProvider.GetRequiredService<ICarriedClassTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<Exception>();

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Transient,
                "the class was decided where the real exception was held, as a remote worker does"
            );
    }

    [Test]
    public async Task A_rebuilt_remote_failure_the_worker_did_not_classify_stays_unclassified()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (RemoteUnclassifiedTrain)
            Scope.ServiceProvider.GetRequiredService<IRemoteUnclassifiedTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<Exception>();

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Unclassified,
                "the worker held the real exception and chose not to classify it; the calling "
                    + "side only has a rebuilt one and does not second-guess it"
            );
        Classifier.Seen.Should().BeNull("the classifier is not asked about a rebuilt failure");
    }

    [Test]
    public async Task A_class_outside_the_enum_carried_through_a_junction_records_unclassified()
    {
        var train = (UndefinedClassInMessageTrain)
            Scope.ServiceProvider.GetRequiredService<IUndefinedClassInMessageTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<InvalidOperationException>();

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Unclassified,
                "a carried value outside FailureClass is recorded as Unclassified, matching "
                    + "RemoteRunJson.TolerantFailureClassConverter"
            );
        Enum.IsDefined(train.SeenClass.NotNull().Value).Should().BeTrue();
    }

    [Test]
    public async Task A_class_in_the_message_of_an_exception_that_is_not_a_TrainException_is_not_recorded()
    {
        var train = (ClassInPlainMessageTrain)
            Scope.ServiceProvider.GetRequiredService<IClassInPlainMessageTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<InvalidOperationException>();

        train
            .SeenClass.Should()
            .Be(
                FailureClass.Unclassified,
                "only a TrainException is rebuilt from a recorded failure, so only its message is "
                    + "read as a record; any other exception's message is its own text"
            );
    }

    [Test]
    public async Task A_type_derived_from_TrainException_with_a_record_shaped_message_is_classified_by_the_host()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (DerivedRecordShapedTrain)
            Scope.ServiceProvider.GetRequiredService<IDerivedRecordShapedTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<DerivedTrainException>();

        Classifier
            .Seen.Should()
            .BeOfType<DerivedTrainException>(
                "only the exact TrainException type is a rebuilt record; a derived type's message "
                    + "is its own text, so the host's classifier decides"
            );
        train.SeenClass.Should().Be(FailureClass.Permanent);
    }

    [Test]
    public async Task A_TrainException_with_a_record_shaped_message_is_classified_by_the_host()
    {
        Classifier.Result = FailureClass.Permanent;
        var train = (RecordShapedMessageTrain)
            Scope.ServiceProvider.GetRequiredService<IRecordShapedMessageTrain>();

        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<TrainException>();

        Classifier
            .Seen.Should()
            .BeOfType<TrainException>(
                "a message is the exception's own text and never a failure record, so text that "
                    + "looks like one cannot choose the class or skip the classifier "
                    + "(Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md)"
            );
        train.SeenClass.Should().Be(FailureClass.Permanent);
        train.SeenJunction.Should().Be(nameof(RecordShapedMessageJunction));
    }

    [Test]
    public async Task A_failed_run_fires_OnFailed_once()
    {
        var train = Resolve();

        await Run(train);

        train
            .FailedHookCalls.Should()
            .Be(1, "a failure takes one path, so the terminal write and its hooks run once");
    }

    private ClassifiedFailingTrain Resolve() =>
        (ClassifiedFailingTrain)Scope.ServiceProvider.GetRequiredService<IClassifiedFailingTrain>();

    private static async Task Run(ClassifiedFailingTrain train)
    {
        var act = async () =>
            await train.Run(Unit.Default, CancellationToken.None).ConfigureAwait(false);
        await act.Should().ThrowAsync<Exception>().ConfigureAwait(false);
    }

    // ── probes ──────────────────────────────────────────────────────

    public class ConfigurableClassifier : IFailureClassifier
    {
        public FailureClass? Result { get; set; }
        public bool Throws { get; set; }
        public Exception? Seen { get; private set; }

        public void Reset()
        {
            Result = null;
            Throws = false;
            Seen = null;
        }

        public FailureClass? Classify(Exception exception)
        {
            Seen = exception;
            if (Throws)
                throw new InvalidOperationException("classifier is broken");
            return Result;
        }
    }

    public class BespokeFailureException(string message) : Exception(message);

    public class ThrowingJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) =>
            throw new BespokeFailureException("the junction could not do the thing");
    }

    public interface IClassifiedFailingTrain : IServiceTrain<Unit, Unit>;

    public class ClassifiedFailingTrain : ServiceTrain<Unit, Unit>, IClassifiedFailingTrain
    {
        public FailureClass? SeenClass { get; private set; }
        public FailureClass? SeenOnExceptionData { get; private set; }
        public int FailedHookCalls { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<ThrowingJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            FailedHookCalls++;
            SeenClass = metadata.FailureClass;
            SeenOnExceptionData = (
                exception.Data["TrainExceptionData"] as TrainExceptionData
            )?.FailureClass;
            return Task.CompletedTask;
        }
    }

    public class CancellingJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) => throw new OperationCanceledException();
    }

    public interface IClassifiedCancellingTrain : IServiceTrain<Unit, Unit>;

    public class ClassifiedCancellingTrain : ServiceTrain<Unit, Unit>, IClassifiedCancellingTrain
    {
        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<CancellingJunction>().Resolve();
    }

    public interface IClassifiedPassingTrain : IServiceTrain<Unit, Unit>;

    public class ClassifiedPassingTrain : ServiceTrain<Unit, Unit>, IClassifiedPassingTrain
    {
        protected override Task<Either<Exception, Unit>> Junctions() =>
            Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    public interface IOutsideJunctionTrain : IServiceTrain<Unit, Unit>;

    public class OutsideJunctionTrain : ServiceTrain<Unit, Unit>, IOutsideJunctionTrain
    {
        public FailureClass? SeenClass { get; private set; }
        public FailureClass? SeenOnExceptionData { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            throw new BespokeFailureException("raised before any junction ran");

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            SeenOnExceptionData = (
                exception.Data["TrainExceptionData"] as TrainExceptionData
            )?.FailureClass;
            return Task.CompletedTask;
        }
    }

    public class CarriedClassJunction : Junction<Unit, Unit>
    {
        // The shape a remote run's failure arrives in: the worker's record, attached by Trax and
        // marked as rebuilt.
        public override Task<Unit> Run(Unit input) =>
            throw RebuiltFailure.Mark(
                new TrainException("upstream timed out"),
                new TrainExceptionData
                {
                    TrainName = "",
                    TrainExternalId = "",
                    Type = "TimeoutException",
                    Junction = "CallUpstream",
                    Message = "upstream timed out",
                    FailureClass = FailureClass.Transient,
                }
            );
    }

    public interface ICarriedClassTrain : IServiceTrain<Unit, Unit>;

    public class CarriedClassTrain : ServiceTrain<Unit, Unit>, ICarriedClassTrain
    {
        public FailureClass? SeenClass { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<CarriedClassJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            return Task.CompletedTask;
        }
    }

    public class RemoteUnclassifiedJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) =>
            throw RebuiltFailure.Mark(
                new TrainException("worker failed"),
                new TrainExceptionData
                {
                    TrainName = "",
                    TrainExternalId = "",
                    Type = "InvalidOperationException",
                    Junction = "RemoteJunction",
                    Message = "worker failed",
                }
            );
    }

    public interface IRemoteUnclassifiedTrain : IServiceTrain<Unit, Unit>;

    public class RemoteUnclassifiedTrain : ServiceTrain<Unit, Unit>, IRemoteUnclassifiedTrain
    {
        public FailureClass? SeenClass { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<RemoteUnclassifiedJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            return Task.CompletedTask;
        }
    }

    private static string RecordJson(int failureClass) =>
        "{\"trainName\":\"a\",\"trainExternalId\":\"b\",\"type\":\"X\",\"junction\":\"J\","
        + "\"message\":\"m\",\"failureClass\":"
        + failureClass.ToString(CultureInfo.InvariantCulture)
        + "}";

    public class UndefinedClassInMessageJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) =>
            throw new InvalidOperationException(RecordJson(42));
    }

    public interface IUndefinedClassInMessageTrain : IServiceTrain<Unit, Unit>;

    public class UndefinedClassInMessageTrain
        : ServiceTrain<Unit, Unit>,
            IUndefinedClassInMessageTrain
    {
        public FailureClass? SeenClass { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<UndefinedClassInMessageJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            return Task.CompletedTask;
        }
    }

    /// <summary>A consumer's own exception type, derived from <see cref="TrainException"/>.</summary>
    public class DerivedTrainException(string message) : TrainException(message);

    public class RecordShapedMessageJunction : Junction<Unit, Unit>
    {
        // A remote system's reply a junction passes on as it is, written to look like a record
        // that names a transient failure in another junction.
        public override Task<Unit> Run(Unit input) =>
            throw new TrainException(RecordJson((int)FailureClass.Transient));
    }

    public interface IRecordShapedMessageTrain : IServiceTrain<Unit, Unit>;

    public class RecordShapedMessageTrain : ServiceTrain<Unit, Unit>, IRecordShapedMessageTrain
    {
        public FailureClass? SeenClass { get; private set; }

        public string? SeenJunction { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<RecordShapedMessageJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            SeenJunction = metadata.FailureJunction;
            return Task.CompletedTask;
        }
    }

    public class DerivedRecordShapedJunction : Junction<Unit, Unit>
    {
        public override Task<Unit> Run(Unit input) =>
            throw new DerivedTrainException(RecordJson((int)FailureClass.Transient));
    }

    public interface IDerivedRecordShapedTrain : IServiceTrain<Unit, Unit>;

    public class DerivedRecordShapedTrain : ServiceTrain<Unit, Unit>, IDerivedRecordShapedTrain
    {
        public FailureClass? SeenClass { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain<DerivedRecordShapedJunction>().Resolve();

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            return Task.CompletedTask;
        }
    }

    public interface IClassInPlainMessageTrain : IServiceTrain<Unit, Unit>;

    /// <summary>
    /// Raises outside any junction, so no junction attaches data and the recorded class comes
    /// from <see cref="Metadata.AddException(Exception)"/> alone.
    /// </summary>
    public class ClassInPlainMessageTrain : ServiceTrain<Unit, Unit>, IClassInPlainMessageTrain
    {
        public FailureClass? SeenClass { get; private set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            throw new InvalidOperationException(RecordJson((int)FailureClass.Permanent));

        protected override Task OnFailed(
            Metadata metadata,
            Exception exception,
            CancellationToken ct
        )
        {
            SeenClass = metadata.FailureClass;
            return Task.CompletedTask;
        }
    }
}

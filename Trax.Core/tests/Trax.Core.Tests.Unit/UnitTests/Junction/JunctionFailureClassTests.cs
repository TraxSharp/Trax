using System.Text.Json;
using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Junction;
using Trax.Core.Tests.Unit.Utils;

namespace Trax.Core.Tests.Unit.UnitTests.Junction;

/// <summary>
/// A junction that fails attaches fresh exception data, and a classification the failure already
/// carried has to survive that. A remote run's worker classifies where it holds the real
/// exception, and the calling side only ever sees the result through a junction.
///
/// <para>Enforces Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md")]
public class JunctionFailureClassTests : TestSetup
{
    [Test]
    public async Task AClassOnARebuiltFailure_SurvivesTheJunction()
    {
        var remote = RebuiltFailure.Mark(
            new TrainException("upstream reply"),
            new TrainExceptionData
            {
                TrainName = "",
                TrainExternalId = "",
                Type = "DbUpdateConcurrencyException",
                Junction = "SaveOrder",
                Message = "row changed",
                FailureClass = FailureClass.Conflict,
            }
        );

        var data = await DataAfterFailing(remote);

        data.FailureClass.Should().Be(FailureClass.Conflict);
        RebuiltFailure
            .Is(remote)
            .Should()
            .BeTrue("the junction replaces the record, not the mark that says it was rebuilt");
    }

    [Test]
    public async Task AClassInATrainExceptionsMessage_IsNotRead()
    {
        // The message is the exception's own text, often a remote system's reply. Reading a class
        // out of it would let that text choose whether the failure is retried.
        var data = await DataAfterFailing(
            new TrainException(
                JsonSerializer.Serialize(
                    new TrainExceptionData
                    {
                        TrainName = "",
                        TrainExternalId = "",
                        Type = "DbUpdateConcurrencyException",
                        Junction = "SaveOrder",
                        Message = "row changed",
                        FailureClass = FailureClass.Conflict,
                    }
                )
            )
        );

        data.FailureClass.Should()
            .BeNull(
                "a failure record is read from attached data only, never from a message "
                    + "(Trax.Docs/adr/0020-a-failure-is-classified-where-it-happens-and-carried.md)"
            );
    }

    [Test]
    public async Task AClassAlreadyAttached_SurvivesTheJunction()
    {
        var nested = new InvalidOperationException("inner");
        nested.Data["TrainExceptionData"] = new TrainExceptionData
        {
            TrainName = "Inner",
            TrainExternalId = "",
            Type = nameof(InvalidOperationException),
            Junction = "InnerJunction",
            Message = "inner",
            FailureClass = FailureClass.Transient,
        };

        var data = await DataAfterFailing(nested);

        data.FailureClass.Should().Be(FailureClass.Transient);
    }

    [Test]
    public async Task AnUnclassifiedFailure_CarriesNoClass()
    {
        var data = await DataAfterFailing(new InvalidOperationException("{not json"));

        data.FailureClass.Should()
            .BeNull("a message that merely starts with a brace is not a record");
    }

    [Test]
    public async Task AClassInAnotherExceptionsMessage_IsNotRead()
    {
        var data = await DataAfterFailing(
            new InvalidOperationException(RecordJson(((int)FailureClass.Permanent).ToString()))
        );

        data.FailureClass.Should().BeNull("no exception's message is read as a failure record");
    }

    [Test]
    public async Task AClassInTheMessage_IsNotReadFromATypeDerivedFromTrainException()
    {
        // A consumer's own exception type deriving from TrainException carries whatever text it
        // was built with, often a remote system's response body.
        var data = await DataAfterFailing(
            new UpstreamErrorException(RecordJson(((int)FailureClass.Transient).ToString()))
        );

        data.FailureClass.Should().BeNull("no exception's message is read as a failure record");
    }

    private sealed class UpstreamErrorException(string body) : TrainException(body);

    [Test]
    public async Task AnUndefinedClassInATrainExceptionsMessage_IsNotRead()
    {
        var data = await DataAfterFailing(new TrainException(RecordJson("42")));

        data.FailureClass.Should().BeNull("no exception's message is read as a failure record");
    }

    [Test]
    public async Task AnUndefinedClassAlreadyAttached_IsCarriedAsUnclassified()
    {
        var nested = new InvalidOperationException("inner");
        nested.Data["TrainExceptionData"] = new TrainExceptionData
        {
            TrainName = "Inner",
            TrainExternalId = "",
            Type = nameof(InvalidOperationException),
            Junction = "InnerJunction",
            Message = "inner",
            FailureClass = (FailureClass)42,
        };

        var data = await DataAfterFailing(nested);

        data.FailureClass.Should().Be(FailureClass.Unclassified);
    }

    private static string RecordJson(string failureClass) =>
        "{\"trainName\":\"a\",\"trainExternalId\":\"b\",\"type\":\"X\","
        + "\"junction\":\"J\",\"message\":\"m\",\"failureClass\":"
        + failureClass
        + "}";

    private static async Task<TrainExceptionData> DataAfterFailing(Exception failure)
    {
        var result = await new Throwing(failure)
            .RailwayJunction(1, UnitTrain.Create())
            .ConfigureAwait(false);

        result.IsLeft.Should().BeTrue();
        return (TrainExceptionData)result.Swap().ValueUnsafe().Data["TrainExceptionData"].NotNull();
    }

    private sealed class Throwing(Exception failure) : Junction<int, int>
    {
        public override Task<int> Run(int input) => throw failure;
    }
}

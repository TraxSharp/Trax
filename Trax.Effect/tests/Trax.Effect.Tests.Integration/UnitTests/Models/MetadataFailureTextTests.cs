using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Services.FailureRedactor;

namespace Trax.Effect.Tests.Integration.UnitTests.Models;

/// <summary>
/// A failure's message and stack trace come from the failing code, or from a remote runner's
/// reply, so <see cref="Metadata.AddException(Exception)"/> bounds them and lets a host redact
/// them before they are written.
/// </summary>
[TestFixture]
public class MetadataFailureTextTests
{
    [Test]
    public void A_long_message_and_stack_trace_are_cut_to_their_stored_length()
    {
        var meta = NewMetadata();

        meta.AddException(Recorded(new string('m', 10_000), new string('s', 10_000)));

        meta.FailureReason.NotNull().Length.Should().Be(Metadata.MaxFailureReasonLength);
        meta.StackTrace.NotNull().Length.Should().Be(Metadata.MaxStackTraceLength);
    }

    [Test]
    public void A_long_message_of_a_plain_exception_is_cut_too()
    {
        var meta = NewMetadata();

        meta.AddException(new InvalidOperationException(new string('m', 10_000)));

        meta.FailureReason.NotNull().Length.Should().Be(Metadata.MaxFailureReasonLength);
    }

    [Test]
    public void The_cut_does_not_split_a_surrogate_pair()
    {
        var meta = NewMetadata();
        var message = new string('m', Metadata.MaxFailureReasonLength - 1) + "\U0001F600";

        meta.AddException(new InvalidOperationException(message));

        meta.FailureReason.Should().Be(new string('m', Metadata.MaxFailureReasonLength - 1));
    }

    [Test]
    public void A_NUL_is_kept_for_the_provider_to_replace_where_it_stood()
    {
        var meta = NewMetadata();

        meta.AddException(new InvalidOperationException("12\03"));

        meta.FailureReason.Should().Be("12\03");
    }

    [Test]
    public void A_short_message_is_recorded_as_it_is()
    {
        var meta = NewMetadata();

        meta.AddException(Recorded("boom", "at X.Run()"));

        meta.FailureReason.Should().Be("boom");
        meta.StackTrace.Should().Be("at X.Run()");
    }

    [Test]
    public void The_redactor_rewrites_the_message_and_the_stack_trace()
    {
        var meta = NewMetadata();

        meta.AddException(
            Recorded("password=hunter2 rejected", "at X.Run() password=hunter2"),
            new MaskingRedactor()
        );

        meta.FailureReason.Should().Be("password=*** rejected");
        meta.StackTrace.Should().Be("at X.Run() password=***");
    }

    [Test]
    public void The_redactor_runs_before_the_cut()
    {
        var meta = NewMetadata();

        meta.AddException(Recorded("short", stackTrace: null), new GrowingRedactor());

        meta.FailureReason.NotNull().Length.Should().Be(Metadata.MaxFailureReasonLength);
    }

    [Test]
    public void A_redactor_that_does_not_override_the_stack_trace_keeps_it()
    {
        var meta = NewMetadata();

        meta.AddException(Recorded("password=hunter2", "at X.Run()"), new MessageOnlyRedactor());

        meta.FailureReason.Should().Be("redacted");
        meta.StackTrace.Should().Be("at X.Run()");
    }

    [Test]
    public void A_redactor_that_throws_withholds_the_text_rather_than_record_it()
    {
        var meta = NewMetadata();
        Exception? reported = null;

        meta.AddException(
            Recorded("password=hunter2", "at X.Run()"),
            new ThrowingRedactor(),
            ex => reported = ex
        );

        meta.FailureReason.Should().Be(Metadata.WithheldFailureReason);
        meta.StackTrace.Should().BeNull();
        meta.FailureException.Should().Be("X", "the type and junction are Trax's, not the text");
        reported.Should().BeOfType<InvalidOperationException>();
    }

    private static Exception Recorded(string message, string? stackTrace) =>
        RebuiltFailure.Mark(
            new TrainException("rebuilt"),
            new TrainExceptionData
            {
                TrainName = "T",
                TrainExternalId = "e",
                Type = "X",
                Junction = "J",
                Message = message,
                StackTrace = stackTrace,
            }
        );

    private static Metadata NewMetadata() =>
        Metadata.Create(
            new CreateMetadata
            {
                Name = "X",
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
            },
            TestTime.Clock
        );

    private sealed class MaskingRedactor : IFailureRedactor
    {
        public string RedactMessage(string message) => Mask(message);

        public string? RedactStackTrace(string stackTrace) => Mask(stackTrace);

        private static string Mask(string text) =>
            text.Replace("hunter2", "***", StringComparison.Ordinal);
    }

    private sealed class GrowingRedactor : IFailureRedactor
    {
        public string RedactMessage(string message) => new('x', 10_000);
    }

    private sealed class MessageOnlyRedactor : IFailureRedactor
    {
        public string RedactMessage(string message) => "redacted";
    }

    private sealed class ThrowingRedactor : IFailureRedactor
    {
        public string RedactMessage(string message) =>
            throw new InvalidOperationException("the redactor is broken");
    }
}

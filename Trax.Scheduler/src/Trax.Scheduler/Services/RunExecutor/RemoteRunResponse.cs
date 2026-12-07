using System.ComponentModel;
using System.Text.Json;
using Trax.Core.Exceptions;

namespace Trax.Scheduler.Services.RunExecutor;

/// <summary>
/// HTTP wire contract for the response from a remote run endpoint.
/// </summary>
/// <remarks>
/// On success, <see cref="OutputJson"/> and <see cref="OutputType"/> carry the serialized train output.
/// On failure, <see cref="IsError"/> is true and the structured error fields carry failure details.
/// The <see cref="MetadataId"/> is included when available so the caller can reference the execution record.
/// </remarks>
/// <param name="MetadataId">The Metadata ID of the execution (0 if metadata was not created)</param>
/// <param name="ExternalId">The external ID of the execution (null on error)</param>
/// <param name="OutputJson">JSON-serialized train output (null for Unit trains or errors)</param>
/// <param name="OutputType">Fully-qualified type name of the output (null for Unit trains or errors)</param>
/// <param name="IsError">Whether the train execution failed</param>
/// <param name="ErrorMessage">Error message when <paramref name="IsError"/> is true</param>
/// <param name="ExceptionType">The .NET exception type name (e.g., "InvalidOperationException") when <paramref name="IsError"/> is true</param>
/// <param name="FailureJunction">The train junction where the failure occurred, extracted from <c>TrainExceptionData</c> if available</param>
/// <param name="StackTrace">The remote stack trace when <paramref name="IsError"/> is true</param>
/// <param name="FailureClass">The runner's classification of the failure (for example transient or permanent), carried so the calling side can decide whether to retry; null on success or from a runner that does not send it</param>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/add-trax-job-runner#infrastructure-types">SDK reference</seealso>
public record RemoteRunResponse(
    long MetadataId,
    string? ExternalId = null,
    string? OutputJson = null,
    string? OutputType = null,
    bool IsError = false,
    string? ErrorMessage = null,
    string? ExceptionType = null,
    string? FailureJunction = null,
    string? StackTrace = null,
    FailureClass? FailureClass = null
)
{
    /// <summary>
    /// The message a client of the calling side may see, chosen by the runner: a train author's
    /// own <see cref="TrainException"/> message, and null for every other failure.
    /// </summary>
    /// <remarks>
    /// An init property rather than a constructor parameter, so the constructor a separately
    /// shipped runner package was built against stays. An older runner omits it, and the calling
    /// side then has no public message. See
    /// <c>Trax.Docs/adr/0028-a-remote-runs-client-message-is-chosen-by-the-runner.md</c>.
    /// </remarks>
    public string? PublicMessage { get; init; }

    /// <summary>
    /// Rebuilds the failure this response reports as the <see cref="TrainException"/> the calling
    /// side records.
    /// </summary>
    /// <remarks>
    /// When the worker sent structured error fields (<see cref="ExceptionType"/> and
    /// <see cref="FailureJunction"/>), the exception carries them as <see cref="TrainExceptionData"/>
    /// in <c>Data["TrainExceptionData"]</c>, which <c>Metadata.AddException()</c> on the calling
    /// side reads into its structured fields (FailureException, FailureJunction, FailureReason),
    /// keeping the worker's <see cref="FailureClass"/>, and is marked with
    /// <see cref="RebuiltFailure"/>, so the calling side's classifier is not asked about it. The
    /// message is the same record as JSON, for a person reading it; nothing in Trax reads a
    /// message as a record. Every executor that reads a remote response uses this, so the
    /// HTTP and Lambda paths record a remote failure the same way. The instance is a
    /// <see cref="RemoteRunException"/> carrying <see cref="PublicMessage"/>.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public TrainException ToTrainException()
    {
        if (ExceptionType is not null)
        {
            var data = new TrainExceptionData
            {
                TrainName = "",
                TrainExternalId = "",
                Type = ExceptionType,
                Junction = FailureJunction ?? "Unknown",
                Message = ErrorMessage ?? "Remote train execution failed",
                // Carried rather than recomputed: the original exception type is gone by now, so
                // re-classifying here would mean matching a type name.
                FailureClass = FailureClass,
            };

            return RebuiltFailure.Mark(
                new RemoteRunException(JsonSerializer.Serialize(data), PublicMessage),
                data
            );
        }

        return new RemoteRunException(
            $"Remote train execution failed: {ErrorMessage}",
            PublicMessage
        );
    }
}

using System.ComponentModel;
using Trax.Core.Exceptions;
using Trax.Core.Functional;
using Trax.Core.Train;
using Trax.Core.Utils;

namespace Trax.Core.Junction;

/// <summary>
/// Base implementation of the IJunction interface that provides Railway-oriented programming support.
/// Junctions are the fundamental building blocks of trains, each performing a single operation
/// and returning either a result or an exception.
/// </summary>
/// <typeparam name="TIn">The input type for this junction</typeparam>
/// <typeparam name="TOut">The output type produced by this junction</typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/trains-and-junctions/junction">SDK reference</seealso>
public abstract class Junction<TIn, TOut> : IJunction<TIn, TOut>
{
    /// <summary>
    /// Structured exception context when a junction fails, including the train name, junction name, and error details.
    /// Set automatically by the railway error handler.
    /// </summary>
    internal TrainExceptionData? ExceptionData { get; private set; }

    /// <summary>
    /// The Either result from the preceding junction in the chain.
    /// Left contains an exception from a previous failure; Right contains this junction's input.
    /// </summary>
    internal Either<Exception, TIn> PreviousResult { get; private set; }

    /// <summary>
    /// This junction's Either result. Left contains the exception on failure; Right contains the output on success.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Either<Exception, TOut> Result { get; private set; }

    /// <summary>
    /// The CancellationToken for the current train execution.
    /// Set automatically by the train before Run is called.
    /// Junction implementations can use this to check for cancellation.
    /// </summary>
    public CancellationToken CancellationToken { get; protected internal set; }

    /// <summary>
    /// The name a run's records give this junction: an inline step's name, or null for the
    /// class's short name.
    /// </summary>
    internal string? StepName { get; init; }

    /// <summary>
    /// The type a run's records say this junction read, where that is not <typeparamref name="TIn"/>:
    /// a bound step reads its parameters one by one.
    /// </summary>
    internal Type? DeclaredInput { get; init; }

    /// <summary>
    /// Whether this junction may answer null, where its own <c>Run</c> cannot say: a bound step
    /// answers what its delegate or method declares. Null reads <c>Run</c>'s annotation.
    /// </summary>
    internal bool? AnswersNull { get; init; }

    /// <summary>The name a run's records give this junction.</summary>
    internal string RecordedName => StepName ?? GetType().Name;

    /// <summary>
    /// The core implementation method that performs the junction's operation.
    /// This must be implemented by derived classes.
    /// </summary>
    /// <param name="input">The input data for this junction</param>
    /// <returns>The output produced by this junction</returns>
    public abstract Task<TOut> Run(TIn input);

    /// <summary>
    /// The token a junction of <paramref name="train"/> honours: the train's, or inside a
    /// <c>Parallel</c> branch, the branch's, which is cancelled when the run is and when a sibling
    /// fails. Internal: Trax's own junction bases read it, and a consumer's junction reads
    /// <see cref="CancellationToken"/>, which is set from it.
    /// </summary>
    internal static CancellationToken TokenFor<TTrainIn, TTrainOut>(
        Train<TTrainIn, TTrainOut> train
    ) => Monad.RunningBranch.TokenFor(train) ?? train.CancellationToken;

    /// <summary>
    /// Railway-oriented implementation that handles the Either monad pattern.
    /// This method:
    /// 1. Short-circuits if the previous junction failed (input is Left)
    /// 2. Propagates the train's CancellationToken to this junction
    /// 3. Checks for cancellation before executing the junction
    /// 4. Attempts to run the junction and return Right(result)
    /// 5. Catches any exceptions and returns Left(exception)
    /// 6. Enriches non-cancellation exceptions with junction context information
    /// </summary>
    /// <param name="previousOutput">Either a result from the previous junction or an exception</param>
    /// <param name="train">Train calling the Junction</param>
    /// <returns>Either the result of this junction or an exception</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual async Task<Either<Exception, TOut>> RailwayJunction<TTrainIn, TTrainOut>(
        Either<Exception, TIn> previousOutput,
        Train<TTrainIn, TTrainOut> train
    )
    {
        PreviousResult = previousOutput;

        // Propagate the token from the train to this junction; inside a Parallel branch, the
        // branch's own, so a sibling's failure can stop it.
        CancellationToken = TokenFor(train);

        // If the previous junction failed, short-circuit and return its exception
        if (previousOutput.IsLeft)
            return previousOutput.Swap().ValueUnsafe();

        // Check cancellation before executing
        CancellationToken.ThrowIfCancellationRequested();

        try
        {
            // Execute the junction and return its result as Right
            Result = Answer(await Run(previousOutput.ValueUnsafe()).ConfigureAwait(false));

            return Result;
        }
        catch (OperationCanceledException) when (CancellationToken.IsCancellationRequested)
        {
            // Let cancellation propagate cleanly without wrapping in junction exception data
            throw;
        }
        catch (Exception e)
        {
            var exceptionData = new TrainExceptionData
            {
                TrainName = train.GetType().Name,
                TrainExternalId = train.ExternalId,
                Junction = RecordedName,
                Type = e.GetType().Name,
                Message = e.Message,
                StackTrace = e.StackTrace,
                FailureClass = FailureClassification.Carried(e),
            };

            ExceptionData = exceptionData;

            // Store structured data on the exception without mutating its message.
            // This preserves the original exception for callers outside Trax,
            // while still making junction context available to Metadata.AddException().
            e.Data["TrainExceptionData"] = exceptionData;

            return e;
        }
    }

    /// <summary>
    /// <paramref name="output"/> on the right side. A null is allowed only where <c>Run</c>
    /// declares its output nullable; anywhere else it fails the junction, naming the fix.
    /// </summary>
    private Either<Exception, TOut> Answer(TOut output)
    {
        if (output is not null)
            return Either<Exception, TOut>.Right(output);

        if (AnswersNull ?? NullableOutput.OfJunction(GetType(), typeof(TIn), typeof(TOut)))
            return Either<Exception, TOut>.RightAllowingNull(output);

        throw new TrainException(
            $"Junction '{StepName ?? GetType().ReadableName()}' answered null, but its output "
                + $"'{typeof(TOut).ReadableName()}' is not nullable. Declare it "
                + $"'{typeof(TOut).ReadableName()}?' if null is an answer."
        );
    }
}

using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Utils;

namespace Trax.Core.Monad;

/// <summary>The chain steps the train methods of the same name call.</summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/train-methods/resolve">SDK reference</seealso>
public partial class Monad<TInput, TReturn>
{
    /// <summary>
    /// Resolves the chain with the provided return value.
    /// This method is used when you already have an Either result to return.
    /// </summary>
    /// <param name="returnType">The Either result to return, unless there's an exception</param>
    /// <returns>Either the provided result or the chain's exception</returns>
    /// <remarks>
    /// Not for a train's <c>Junctions()</c>: a declaration names the junction that produces the
    /// result rather than stating it, so reading a chain that ends this way records a refusal
    /// and the host will not start.
    /// </remarks>
    public Either<Exception, TReturn> Resolve(Either<Exception, TReturn> returnType)
    {
        if (Recorder is not null)
        {
            Recorder.Refuse(
                "it ends with Resolve(value), which states the result instead of declaring the "
                    + "junction that produces it. End the chain with Resolve() and chain a "
                    + $"junction that produces '{typeof(TReturn).FullName ?? typeof(TReturn).Name}'."
            );

            return new ChainRecordedException();
        }

        return Exception ?? returnType;
    }

    /// <summary>
    /// Resolves the chain by extracting the result from Memory.
    /// This is typically the last method called in a train's Junctions implementation.
    /// </summary>
    /// <returns>Either the chain's result or an exception</returns>
    public Either<Exception, TReturn> Resolve()
    {
        if (Recorder is not null)
        {
            Recorder.Record(ChainStepKind.Resolve, junction: null, tIn: null, typeof(TReturn));

            // A recorded chain produces no value. The Left is a sentinel the reader discards;
            // returning a default Right would put a null on the right track for a reference TReturn.
            return new ChainRecordedException();
        }

        FailUnreachedResumePoint();

        if (Exception is not null)
            return Exception;

        if (ShortCircuitValueSet)
            return Answer(ShortCircuitValue);

        // A null answer takes its type out of Memory, so a value there now was put there after
        // it (a tuple's element, an Extract, a Parallel's join) and is the answer instead.
        if (NullAnswers.Contains(typeof(TReturn)) && !Memory.ContainsKey(typeof(TReturn)))
            return Answer(default);

        var result = this.ExtractTypeFromMemory<TReturn, TInput, TReturn>(missing =>
            $"Train '{Train.GetType().ReadableName()}' needs '{missing.ReadableName()}' for "
            + "Resolve() to return"
        );

        // Checked before the value: a missing value type comes back as its default, not null.
        if (Exception is not null)
            return Exception;

        return Answer((TReturn?)result);
    }

    /// <summary>
    /// The train's result. A null is allowed only where the train's <c>Junctions()</c> declares
    /// its output nullable; anywhere else it fails the run, naming the fix.
    /// </summary>
    private Either<Exception, TReturn> Answer(TReturn? value)
    {
        if (value is not null)
            return Either<Exception, TReturn>.Right(value);

        if (NullableOutput.OfTrain(Train.GetType(), typeof(TReturn)))
            return Either<Exception, TReturn>.RightAllowingNull(value);

        var name = typeof(TReturn).ReadableName();
        return new TrainException(
            $"Train '{Train.GetType().ReadableName()}' answered null, but its output '{name}' is "
                + $"not nullable. Declare it '{name}?' in the train if null is an answer."
        );
    }
}

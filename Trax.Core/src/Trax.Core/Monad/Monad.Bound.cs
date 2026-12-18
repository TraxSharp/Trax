using System.Reflection;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Core.Train;
using Trax.Core.Utils;

namespace Trax.Core.Monad;

/// <summary>The inline steps, and the classes whose <c>Run</c> parameters are bound one by one.</summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/train-methods/chain">SDK reference</seealso>
public partial class Monad<TInput, TReturn>
{
    private static readonly MethodInfo RunBoundMethod = typeof(Monad<TInput, TReturn>)
        .GetMethod(nameof(RunBound), BindingFlags.NonPublic | BindingFlags.Instance)
        .NotNull();

    /// <summary>
    /// Runs <paramref name="step"/> as a named step of the chain. Each of its parameters is found
    /// the way a junction's constructor argument is, in Memory by its type and then in the
    /// container; a <see cref="CancellationToken"/> parameter gets the step's token. What it
    /// returns is stored in Memory under its type: a value, or the result of a
    /// <see cref="Task{TResult}"/> or <see cref="ValueTask{TResult}"/>, and <c>Unit</c> for
    /// nothing.
    /// </summary>
    /// <remarks>
    /// The step is recorded, numbered and reported under <paramref name="name"/>, as a junction
    /// class is under its type's name. It may read only its parameters: a lambda that captures a
    /// local, a parameter or the train is refused when the chain is read.
    /// </remarks>
    /// <param name="name">
    /// The step's name, such as <c>"RefundInFull"</c>: letters, digits and underscores.
    /// </param>
    /// <param name="step">A lambda or static method, such as <c>(RefundCase r) =&gt; ...</c>.</param>
    public MonadTask<TInput, TReturn> Chain(string name, Delegate step)
    {
        ArgumentNullException.ThrowIfNull(step);

        var bound = BoundRun.OfDelegate(name ?? "", step);

        return Recorder is not null
            ? RecordBound(ChainStepKind.Chain, bound, junction: null)
            : new(ChainBoundAsync(bound));
    }

    /// <summary>
    /// Records a bound step, refusing one that cannot run. A class's constructor is checked as a
    /// junction class's is.
    /// </summary>
    private MonadTask<TInput, TReturn> RecordBound(
        ChainStepKind kind,
        BoundRun bound,
        Type? junction
    )
    {
        var recorder = Recorder.NotNull();
        var built = junction is not null;

        if (bound.Problem is { } problem)
            recorder.RefuseStep(kind, junction, $"{kind}(\"{bound.Name}\"): {problem}");

        if (junction is not null && MonadExtensions.JunctionConstructorProblem(junction) is { } p)
        {
            recorder.RefuseStep(kind, junction, $"{kind}<{junction.ReadableName()}>: {p}");
            built = false;
        }

        recorder.RecordBound(
            new ChainStep(kind, junction, bound.Input, bound.Output) { Name = bound.Name },
            (object?)junction ?? bound.Method,
            bound.Arguments,
            built
        );

        return new MonadTask<TInput, TReturn>(Task.FromResult(this));
    }

    private Task<Monad<TInput, TReturn>> ChainBoundAsync(BoundRun bound)
    {
        if (Exception is not null)
            return Task.FromResult(this);

        if (bound.Problem is { } problem)
        {
            Exception ??= new TrainException(problem);
            return Task.FromResult(this);
        }

        if (SkipStep(bound.Name))
            return Task.FromResult(this);

        return RunBoundAsync(bound, bound.Target);
    }

    private Task<Monad<TInput, TReturn>> ChainBoundClassAsync<TJunction>(BoundRun bound)
        where TJunction : class
    {
        if (Exception is not null)
            return Task.FromResult(this);

        if (bound.Problem is { } problem)
        {
            Exception ??= new TrainException(problem);
            return Task.FromResult(this);
        }

        // A resumed run skips the step before building its class.
        if (SkipStep(bound.Name))
            return Task.FromResult(this);

        var instance = this.InitializeJunction<TJunction, TInput, TReturn>();

        return instance is null ? Task.FromResult(this) : RunBoundAsync(bound, instance);
    }

    /// <summary>
    /// Finds each argument of <paramref name="bound"/> and runs it, as a junction of the kind the
    /// train makes.
    /// </summary>
    private Task<Monad<TInput, TReturn>> RunBoundAsync(BoundRun bound, object? target)
    {
        var arguments = new List<object?>(bound.Arguments.Count);

        foreach (var type in bound.Arguments)
        {
            arguments.Add(
                (object?)
                    this.ExtractTypeFromMemory(
                        type,
                        missing =>
                            $"Step '{bound.Name}' (train '{Train.GetType().ReadableName()}') "
                            + $"needs '{missing.ReadableName()}' as a parameter"
                    )
            );

            if (Exception is not null)
                return Task.FromResult(this);
        }

        return (Task<Monad<TInput, TReturn>>)
            RunBoundMethod
                .MakeGenericMethod(bound.Output)
                .Invoke(this, [bound, target, arguments])
                .NotNull();
    }

    private async Task<Monad<TInput, TReturn>> RunBound<TOut>(
        BoundRun bound,
        object? target,
        IReadOnlyList<object?> arguments
    )
    {
        var junction = Train.BoundJunctions.Create<TOut>(bound, target);

        var (monad, _) = await RunJunction<
            IJunction<IReadOnlyList<object?>, TOut>,
            IReadOnlyList<object?>,
            TOut
        >(junction, Either<Exception, IReadOnlyList<object?>>.Right(arguments), bound.Name)
            .ConfigureAwait(false);

        return monad;
    }
}

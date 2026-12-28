using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Trax.Core.Functional;
using Trax.Core.Utils;

namespace Trax.Core.Junction;

/// <summary>
/// A step whose parameters Trax binds one by one: an inline step's delegate, or the <c>Run</c>
/// method of a class that does not implement <see cref="IJunction{TIn, TOut}"/>. Each parameter
/// is found the way a junction's constructor argument is, in Memory by its type and then in the
/// container, except a <see cref="CancellationToken"/>, which is the step's token.
/// </summary>
internal sealed class BoundRun
{
    private const BindingFlags InstanceMethods = BindingFlags.Public | BindingFlags.Instance;

    private static readonly ConcurrentDictionary<Type, BoundRun?> Classes = new();

    private BoundRun(string name, string recordedName, MethodInfo method, object? target)
    {
        Name = name;
        RecordedName = recordedName;
        Method = method;
        Target = target;
        Parameters = method.GetParameters();
        Arguments = Parameters
            .Select(p => p.ParameterType)
            .Where(t => t != typeof(CancellationToken))
            .ToList();
        Output = OutputOf(method.ReturnType);
        Problem = ProblemWith(method);
    }

    /// <summary>The name the step's node is numbered under, and a run's steps are told apart by.</summary>
    public string Name { get; }

    /// <summary>
    /// The name a run's junction record carries: the inline step's name, or the class's short
    /// name, as a class junction's record carries.
    /// </summary>
    public string RecordedName { get; }

    /// <summary>The method the step runs.</summary>
    public MethodInfo Method { get; }

    /// <summary>What a delegate's method runs on; null for a class, whose instance is built per run.</summary>
    public object? Target { get; }

    private ParameterInfo[] Parameters { get; }

    /// <summary>The types the step reads, in parameter order, the token left out.</summary>
    public IReadOnlyList<Type> Arguments { get; }

    /// <summary>The type the step puts in Memory: what it returns, or <see cref="Unit"/> for nothing.</summary>
    public Type Output { get; }

    /// <summary>Why the step cannot run, or null when it can.</summary>
    public string? Problem { get; private init; }

    /// <summary>
    /// What the step reads, as one type: its one argument, a tuple of several, or null for none.
    /// The graph shows it as the step's input.
    /// </summary>
    public Type? Input =>
        Arguments.Count switch
        {
            0 => null,
            1 => Arguments[0],
            <= 7 => TupleOf(Arguments),
            _ => null,
        };

    /// <summary>Whether the step declares its output nullable, so it may answer null.</summary>
    public bool OutputNullable =>
        Nullable.GetUnderlyingType(Output) is not null || OutputAnnotatedNullable(Method);

    /// <summary>
    /// An inline step named <paramref name="name"/> that runs <paramref name="step"/>.
    /// </summary>
    public static BoundRun OfDelegate(string name, Delegate step) =>
        new(name, name, step.Method, step.Target)
        {
            Problem = NameProblem(name) ?? CaptureProblem(name, step) ?? ProblemWith(step.Method),
        };

    /// <summary>
    /// The <c>Run</c> method of <paramref name="junction"/>, when it is a class that does not
    /// implement <see cref="IJunction{TIn, TOut}"/> and has public instance methods named
    /// <c>Run</c>; null for any other type. A class with more than one is returned with its
    /// problem set.
    /// </summary>
    public static BoundRun? OfClass(Type junction) => Classes.GetOrAdd(junction, Find);

    private static BoundRun? Find(Type junction)
    {
        if (!junction.IsClass || ImplementsJunction(junction))
            return null;

        var runs = junction
            .GetMethods(InstanceMethods)
            .Where(m => string.Equals(m.Name, "Run", StringComparison.Ordinal))
            .ToList();

        if (runs.Count == 0)
            return null;

        var bound = new BoundRun(junction.ReadableName(), junction.Name, runs[0], target: null);

        return runs.Count == 1
            ? bound
            : new BoundRun(bound.Name, bound.RecordedName, runs[0], target: null)
            {
                Problem =
                    $"'{junction.ReadableName()}' has {runs.Count} public Run methods; Trax "
                    + "binds the parameters of exactly one. Give it one.",
            };
    }

    private static bool ImplementsJunction(Type type) =>
        type.GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJunction<,>));

    /// <summary>
    /// Runs the step on <paramref name="target"/> with <paramref name="arguments"/>, one for each
    /// type in <see cref="Arguments"/>, handing every token parameter <paramref name="token"/>.
    /// </summary>
    public async Task<TOut> Invoke<TOut>(
        object? target,
        IReadOnlyList<object?> arguments,
        CancellationToken token
    )
    {
        var values = new object?[Parameters.Length];
        var next = 0;

        for (var i = 0; i < Parameters.Length; i++)
            values[i] =
                Parameters[i].ParameterType == typeof(CancellationToken)
                    ? token
                    : arguments[next++];

        object? answer;

        try
        {
            answer = Method.Invoke(target, values);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(e.InnerException);
            throw;
        }

        return await Await<TOut>(answer).ConfigureAwait(false);
    }

    private static async Task<TOut> Await<TOut>(object? answer)
    {
        switch (answer)
        {
            case Task<TOut> task:
                return await task.ConfigureAwait(false);
            case ValueTask<TOut> valueTask:
                return await valueTask.ConfigureAwait(false);
            case Task task:
                await task.ConfigureAwait(false);
                return (TOut)(object)Unit.Default;
            case ValueTask valueTask:
                await valueTask.ConfigureAwait(false);
                return (TOut)(object)Unit.Default;
        }

        if (typeof(TOut) == typeof(Unit) && answer is null)
            return (TOut)(object)Unit.Default;

        // A null is handed on as it is: the junction decides whether the step may answer null.
        return Either<Exception, TOut>.RightAllowingNull((TOut?)answer).ValueUnsafe();
    }

    private static Type OutputOf(Type returned)
    {
        if (returned == typeof(void) || returned == typeof(Task) || returned == typeof(ValueTask))
            return typeof(Unit);

        if (IsTaskOf(returned))
            return returned.GetGenericArguments()[0];

        return returned;
    }

    private static bool IsTaskOf(Type returned) =>
        returned.IsGenericType
        && (
            returned.GetGenericTypeDefinition() == typeof(Task<>)
            || returned.GetGenericTypeDefinition() == typeof(ValueTask<>)
        );

    private static bool OutputAnnotatedNullable(MethodInfo method)
    {
        var info = new NullabilityInfoContext().Create(method.ReturnParameter);

        // Only an awaited answer is unwrapped, as OutputOf does: List<T?> is not a nullable output.
        if (IsTaskOf(method.ReturnType))
            info = info.GenericTypeArguments[0];

        return info.ReadState == NullabilityState.Nullable;
    }

    private static Type TupleOf(IReadOnlyList<Type> types) =>
        types.Count switch
        {
            2 => typeof(ValueTuple<,>).MakeGenericType([.. types]),
            3 => typeof(ValueTuple<,,>).MakeGenericType([.. types]),
            4 => typeof(ValueTuple<,,,>).MakeGenericType([.. types]),
            5 => typeof(ValueTuple<,,,,>).MakeGenericType([.. types]),
            6 => typeof(ValueTuple<,,,,,>).MakeGenericType([.. types]),
            _ => typeof(ValueTuple<,,,,,,>).MakeGenericType([.. types]),
        };

    /// <summary>
    /// Why a step's name cannot number its node: a step is told apart from the others by it, so
    /// it reads as a C# identifier and is not the name of another kind of step.
    /// </summary>
    private static string? NameProblem(string name)
    {
        if (
            string.IsNullOrEmpty(name)
            || !(char.IsLetter(name[0]) || name[0] == '_')
            || !name.All(c => char.IsLetterOrDigit(c) || c == '_')
        )
            return $"The inline step name '{name}' is not a name: use letters, digits and "
                + "underscores, starting with a letter, such as \"RefundInFull\".";

        if (
            Enum.GetNames<Monad.ChainStepKind>().Contains(name, StringComparer.Ordinal)
            || string.Equals(name, "Junction", StringComparison.Ordinal)
        )
            return $"The inline step name '{name}' is the name of a kind of step. Name what the "
                + "step does.";

        return null;
    }

    /// <summary>
    /// Why a delegate cannot be an inline step because it holds state: a lambda that captures a
    /// local, a parameter or <see langword="this"/>, or a method of an object. An inline step is part of
    /// the declaration, which is read once and run many times, so it may read only what it is
    /// handed.
    /// </summary>
    private static string? CaptureProblem(string name, Delegate step)
    {
        if (step.Target is null)
            return null;

        var type = step.Target.GetType();

        if (
            type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
            && type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            ).Length == 0
        )
            return null;

        return $"The inline step '{name}' captures state ('{type.ReadableName()}'): it reads a "
            + "local, a parameter, the train or another object rather than only its own "
            + "parameters. Take what it needs as parameters, from Memory or the container, or "
            + "make it a static lambda.";
    }

    private static string? ProblemWith(MethodInfo method)
    {
        if (method.ContainsGenericParameters)
            return $"'{method.Name}' is generic, so Trax cannot tell what to hand it.";

        var byRef = method.GetParameters().FirstOrDefault(p => p.ParameterType.IsByRef);

        if (byRef is not null)
            return $"The parameter '{byRef.Name}' is passed by reference; Trax hands each "
                + "parameter a value.";

        var arguments = method
            .GetParameters()
            .Count(p => p.ParameterType != typeof(CancellationToken));

        return arguments > 7
            ? $"'{method.Name}' takes {arguments.ToString(CultureInfo.InvariantCulture)} parameters besides its token; a step takes at "
                + "most seven. Group the values it reads into a type of their own."
            : null;
    }
}

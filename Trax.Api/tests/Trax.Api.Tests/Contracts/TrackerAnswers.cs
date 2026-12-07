using System.Collections.Concurrent;

namespace Trax.Api.Tests.Contracts;

/// <summary>
/// What each Tracker train answers, by its input type, so a test decides the answer and the
/// trains need one junction between them. Each entry also counts its runs.
/// </summary>
public static class TrackerAnswers
{
    private static readonly ConcurrentDictionary<Type, Func<object, object>> Answers = new();
    private static readonly ConcurrentDictionary<Type, int> Runs = new();

    public static void Set<TIn, TOut>(Func<TIn, TOut> answer)
        where TIn : notnull
        where TOut : notnull => Answers[typeof(TIn)] = input => answer((TIn)input);

    private static readonly ConcurrentDictionary<Type, Func<Task>> Holds = new();

    /// <summary>
    /// Holds each run of the train taking <typeparamref name="TIn"/> until <paramref name="hold"/>'s
    /// task completes, before it answers; null lets runs answer at once.
    /// </summary>
    public static void Hold<TIn>(Func<Task>? hold)
    {
        if (hold is null)
            Holds.TryRemove(typeof(TIn), out _);
        else
            Holds[typeof(TIn)] = hold;
    }

    internal static Task HoldOf<TIn>() =>
        Holds.TryGetValue(typeof(TIn), out var hold) ? hold() : Task.CompletedTask;

    public static int RunsOf<TIn>() => Runs.GetValueOrDefault(typeof(TIn));

    internal static TOut Answer<TIn, TOut>(TIn input)
        where TIn : notnull
    {
        Runs.AddOrUpdate(typeof(TIn), 1, (_, n) => n + 1);
        return Answers.TryGetValue(typeof(TIn), out var answer)
            ? (TOut)answer(input)
            : throw new InvalidOperationException($"No answer set for {typeof(TIn).Name}.");
    }
}

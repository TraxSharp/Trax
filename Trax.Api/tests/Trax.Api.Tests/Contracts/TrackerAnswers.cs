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

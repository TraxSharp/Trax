using Trax.Core.Decisions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The decisions the host file of the machines a host serves declares, each by the machine and state that decides it
/// and by its name, with the question each is asked as. Registered by <c>AddStateMachines</c> only when the host file
/// declares one, which is also what registers <see cref="IDecideTrain"/>.
/// </summary>
internal sealed class DecisionCatalog
{
    private readonly Dictionary<(string Machine, string State), DeclaredDecision> _byState;
    private readonly Dictionary<string, DeclaredDecision> _byName;
    private readonly Dictionary<string, DataQuestion> _questions;

    private DecisionCatalog(
        Dictionary<(string Machine, string State), DeclaredDecision> byState,
        Dictionary<string, DeclaredDecision> byName,
        Dictionary<string, DataQuestion> questions
    )
    {
        _byState = byState;
        _byName = byName;
        _questions = questions;
    }

    /// <summary>
    /// The decisions <paramref name="host"/> declares, or null when it declares none.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Two states declare different decisions under one name, or a decision cannot be asked as a question.
    /// </exception>
    internal static DecisionCatalog? Of(HostFile host)
    {
        var byState = new Dictionary<(string, string), DeclaredDecision>();
        var byName = new Dictionary<string, DeclaredDecision>(StringComparer.Ordinal);
        foreach (var (machine, entry) in host.Machines.OrderBy(m => m.Key, StringComparer.Ordinal))
        foreach (var (state, invoke) in entry.Invokes.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            if (invoke.Decision is not { } decision)
                continue;
            byState[(machine, state)] = decision;
            if (byName.TryGetValue(decision.Name, out var other))
            {
                if (
                    !string.Equals(
                        CanonicalJson.Serialize(other.ToJson(named: true)),
                        CanonicalJson.Serialize(decision.ToJson(named: true)),
                        StringComparison.Ordinal
                    )
                )
                    throw new InvalidOperationException(
                        $"The host file declares the decision '{decision.Name}' twice, differently: {machine} "
                            + $"decides it in {state} with other words, answers, bars or decider. Derive the "
                            + "machines again from one lexicon."
                    );
                continue;
            }
            byName[decision.Name] = decision;
        }
        if (byName.Count == 0)
            return null;

        var questions = new Dictionary<string, DataQuestion>(StringComparer.Ordinal);
        foreach (var (name, decision) in byName)
        {
            var question = QuestionOf(decision);
            if (question.Problems() is { Count: > 0 } problems)
                throw new InvalidOperationException(
                    $"The decision '{name}' in the host file cannot be asked: it {string.Join(' ', problems)}"
                );
            questions[name] = question;
        }
        return new DecisionCatalog(byState, byName, questions);
    }

    /// <summary>Every decider key a decision names, in order.</summary>
    internal IReadOnlyList<string> DeciderKeys =>
        _byName
            .Values.Select(d => d.Decider)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Every decision, by name, in order.</summary>
    internal IEnumerable<DeclaredDecision> Decisions =>
        _byName.Values.OrderBy(d => d.Name, StringComparer.Ordinal);

    /// <summary>The decision <paramref name="machine"/> makes in <paramref name="state"/>, or null.</summary>
    internal DeclaredDecision? At(string machine, string state) =>
        _byState.GetValueOrDefault((machine, state));

    /// <summary>The decision named <paramref name="name"/>, or null.</summary>
    internal DeclaredDecision? Named(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The question <paramref name="decision"/> is asked as.</summary>
    internal DataQuestion Question(DeclaredDecision decision) => _questions[decision.Name];

    // The decision as Core asks it: its name is the question's key, each option its option with its bar, the
    // decision's bar the question's, and its decider the keyed one the question names.
    private static DataQuestion QuestionOf(DeclaredDecision decision) =>
        new(
            decision.Kind switch
            {
                DeclaredDecision.YesNoKind => DataQuestionKind.YesNo,
                DeclaredDecision.ScoreKind => DataQuestionKind.Score,
                _ => DataQuestionKind.Choice,
            },
            decision.Name,
            decision.Question,
            decision.Options.Select(o => new DataOption(o.Name, o.Description, o.AtLeast)).ToList()
        )
        {
            RequireConfidence = decision.AtLeast ?? 0,
            DecidedBy = decision.Decider,
        };
}

namespace Trax.Core.Monad;

/// <summary>
/// Collects the steps a train declares while its junction chain is being read.
/// </summary>
/// <remarks>
/// A monad carrying a recorder answers every chain call by writing the call's type arguments
/// here and returning immediately. No junction runs and no junction is resolved, so reading a
/// chain is safe to do at host startup for every registered train. The one thing looked up is each
/// decider a decision step names, so one that vets questions
/// (<see cref="Trax.Core.Decisions.IVetsQuestions"/>) can refuse what it cannot answer; none is
/// asked to decide.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/train-methods/declared-chain">SDK reference</seealso>
public sealed class ChainRecorder
{
    internal ChainRecorder() { }

    /// <summary>
    /// A recorder for one track of a routing step, sharing the question keys of the chain it is
    /// part of.
    /// </summary>
    internal ChainRecorder(ChainRecorder chain)
    {
        _chain = chain;
        _questionKeys = chain._questionKeys;
        InBranch = chain.InBranch;
        _shortCircuitBefore = chain.AfterShortCircuit;
    }

    private readonly bool _shortCircuitBefore;

    /// <summary>The chain a track or branch recorder belongs to, or null for the train's own.</summary>
    private readonly ChainRecorder? _chain;

    /// <summary>
    /// The options the latest choice recorded for each decision type offered, in this chain.
    /// </summary>
    private readonly Dictionary<Type, IReadOnlyList<string>> _offered = [];

    /// <summary>
    /// Notes that the step being recorded decides <paramref name="decision"/> as a choice between
    /// <paramref name="options"/>, so a later <c>Switch</c> on it can be checked for a track for
    /// each.
    /// </summary>
    internal void NoteOffered(Type decision, IReadOnlyList<string> options) =>
        _offered[decision] = options;

    /// <summary>
    /// The options the choice that decided <paramref name="decision"/> offered, from the latest
    /// step that decided it in this chain or, failing that, in the chain this track or branch
    /// belongs to; null when no step recorded here decided it.
    /// </summary>
    internal IReadOnlyList<string>? Offered(Type decision) =>
        _offered.GetValueOrDefault(decision) ?? _chain?.Offered(decision);

    /// <summary>
    /// True when a <c>ShortCircuit</c> comes before the step about to be recorded, in this chain
    /// or in the chain a track or branch of it belongs to.
    /// </summary>
    internal bool AfterShortCircuit =>
        _shortCircuitBefore || _steps.Exists(s => s.Kind == ChainStepKind.ShortCircuit);

    /// <summary>
    /// True while recording a branch of a <c>Parallel</c> step, or a track inside one, where a
    /// step that changes the run as a whole (a short circuit, a call on the train itself) cannot
    /// be told apart from its siblings' and is refused.
    /// </summary>
    internal bool InBranch { get; init; }

    /// <summary>
    /// The type each question key was first asked about, across the whole chain and its tracks.
    /// </summary>
    private readonly Dictionary<string, Type> _questionKeys = [];

    /// <summary>
    /// Notes that the chain asks about <paramref name="about"/> under <paramref name="key"/>, and
    /// returns the other type the chain already asked about under that key, or null.
    /// </summary>
    internal Type? ClaimQuestionKey(string key, Type about)
    {
        if (_questionKeys.TryAdd(key, about))
            return null;

        return _questionKeys[key] == about ? null : _questionKeys[key];
    }

    private readonly List<ChainStep> _steps = [];

    private readonly List<string> _refusals = [];

    private readonly List<RecordedRefusal> _recordedRefusals = [];

    private readonly System.Collections.Generic.HashSet<int> _builtSteps = [];

    private readonly Dictionary<int, IReadOnlyList<ChainTrack>> _tracks = [];

    private readonly Dictionary<int, List<Type>> _requirements = [];

    /// <summary>
    /// The tracks of the routing step at <paramref name="stepIndex"/>, or none for any other step.
    /// </summary>
    public IReadOnlyList<ChainTrack> TracksAt(int stepIndex) =>
        _tracks.TryGetValue(stepIndex, out var tracks) ? tracks : [];

    internal void RecordTracks(int stepIndex, IReadOnlyList<ChainTrack> tracks) =>
        _tracks[stepIndex] = tracks;

    /// <summary>
    /// Notes a service the step at <paramref name="stepIndex"/> resolves besides its junction, such
    /// as a shadow decider, so verification can check it is supplied.
    /// </summary>
    internal void RecordRequirement(int stepIndex, Type service)
    {
        if (!_requirements.TryGetValue(stepIndex, out var services))
            _requirements[stepIndex] = services = [];

        services.Add(service);
    }

    internal IReadOnlyList<Type> RequirementsAt(int stepIndex) =>
        _requirements.TryGetValue(stepIndex, out var services) ? services : [];

    /// <summary>The steps declared, in the order the chain declares them.</summary>
    /// <remarks>
    /// A step naming a type that is not a junction is still listed, with no input or output, so a
    /// step's index is its written position whether or not an earlier step was refused.
    /// </remarks>
    public IReadOnlyList<ChainStep> Steps => _steps;

    /// <summary>
    /// Things the declaration did that no step can express, such as stating its result directly
    /// or awaiting work, each phrased for whoever has to fix it.
    /// </summary>
    /// <remarks>
    /// <see cref="ChainVerification.Verify(ChainRecorder, Type, Type, Func{Type, bool}?)"/> reports
    /// each of these as a <see cref="ChainFault"/> with <see cref="ChainFault.IsRefusal"/> set,
    /// carrying the step it belongs to.
    /// </remarks>
    public IReadOnlyList<string> Refusals => _refusals;

    internal IReadOnlyList<RecordedRefusal> RecordedRefusals => _recordedRefusals;

    internal void Record(ChainStepKind kind, Type? junction, Type? tIn, Type? tOut) =>
        _steps.Add(new ChainStep(kind, junction, tIn, tOut));

    /// <summary>
    /// Records a step whose junction Trax builds from its constructor, so verification can check
    /// that constructor's arguments when asked to.
    /// </summary>
    internal void RecordBuilt(ChainStepKind kind, Type junction, Type tIn, Type tOut)
    {
        _builtSteps.Add(_steps.Count);
        Record(kind, junction, tIn, tOut);
    }

    internal bool IsBuilt(int stepIndex) => _builtSteps.Contains(stepIndex);

    private readonly Dictionary<int, (object Identity, IReadOnlyList<Type> Arguments)> _bound = [];

    /// <summary>
    /// Records a bound step: an inline step, or a class whose <c>Run</c> parameters are bound one
    /// by one. <paramref name="identity"/> is what the step runs, its delegate's method or its
    /// class, which tells two steps of the same name apart; <paramref name="arguments"/> are the
    /// types it reads, each from Memory or the container.
    /// </summary>
    internal void RecordBound(
        ChainStep step,
        object identity,
        IReadOnlyList<Type> arguments,
        bool built
    )
    {
        _bound[_steps.Count] = (identity, arguments);

        if (built)
            _builtSteps.Add(_steps.Count);

        _steps.Add(step);
    }

    /// <summary>
    /// The types the bound step at <paramref name="stepIndex"/> reads, or null when it is not a
    /// bound step.
    /// </summary>
    internal IReadOnlyList<Type>? ArgumentsAt(int stepIndex) =>
        _bound.TryGetValue(stepIndex, out var bound) ? bound.Arguments : null;

    /// <summary>
    /// What tells the step at <paramref name="stepIndex"/> apart from another step under the same
    /// name: a bound step's method or class, a junction's or checkpoint's type, or null.
    /// </summary>
    private object? IdentityAt(int stepIndex) =>
        _bound.TryGetValue(stepIndex, out var bound)
            ? bound.Identity
            : ChainNodeScope.KeyType(_steps[stepIndex]);

    private readonly List<object> _instances = [];

    /// <summary>Notes a junction instance a step of this chain was handed.</summary>
    internal void NoteInstance(object instance) => _instances.Add(instance);

    /// <summary>
    /// Every junction instance this chain's steps, and its tracks' and branches' steps, were
    /// handed.
    /// </summary>
    internal IEnumerable<object> Instances() =>
        _instances.Concat(_tracks.Values.SelectMany(t => t).SelectMany(t => t.Steps.Instances()));

    /// <summary>
    /// Refuses two different junctions, or checkpoint states, that the chain's steps name by the
    /// same short name.
    /// </summary>
    /// <remarks>
    /// A node's id names its junction or checkpoint by its short name, so two
    /// different types called <c>Fetch</c> would be told apart only by their position, and
    /// replacing one by the other would leave the graph, its hash, and a resume against it
    /// unchanged. A run numbers its steps as it reaches them, without the whole chain to hand, so
    /// it cannot qualify one name only where another collides; the chain is refused instead.
    /// </remarks>
    internal void RefuseAmbiguousNames()
    {
        var named = new Dictionary<string, object>(StringComparer.Ordinal);
        var refused = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        Visit(this);

        void Visit(ChainRecorder chain)
        {
            for (var i = 0; i < chain.Steps.Count; i++)
            {
                var step = chain.Steps[i];

                if (chain.IdentityAt(i) is { } identity)
                {
                    var key = ChainNodeScope.KeyOf(step);

                    if (
                        !named.TryAdd(key, identity)
                        && !named[key].Equals(identity)
                        && refused.Add(key)
                    )
                        Refuse(
                            $"{Describe(named[key])} and {Describe(identity)} are both named "
                                + $"'{key}', so the ids of their steps cannot tell them apart. "
                                + "Rename one."
                        );
                }

                foreach (var track in chain.TracksAt(i))
                    Visit(track.Steps);
            }
        }
    }

    private static string Describe(object identity) =>
        identity switch
        {
            Type type => $"'{type.FullName}'",
            System.Reflection.MethodInfo method =>
                $"an inline step declared in '{method.DeclaringType?.FullName}'",
            _ => $"'{identity}'",
        };

    /// <summary>
    /// Refuses the chain as a whole, for something no single step did.
    /// </summary>
    internal void Refuse(string reason) =>
        Add(new RecordedRefusal(StepIndex: null, Kind: null, Junction: null, reason));

    /// <summary>
    /// Refuses the step about to be recorded. The caller records that step next, so the refusal
    /// carries the step's written position.
    /// </summary>
    internal void RefuseStep(ChainStepKind kind, Type? junction, string reason) =>
        Add(new RecordedRefusal(_steps.Count, kind, junction, reason));

    /// <summary>
    /// Refuses a step already recorded, for a refusal found inside one of a routing step's tracks.
    /// </summary>
    internal void RefuseRecordedStep(
        int stepIndex,
        ChainStepKind kind,
        Type? junction,
        string reason
    ) => Add(new RecordedRefusal(stepIndex, kind, junction, reason));

    private void Add(RecordedRefusal refusal)
    {
        _refusals.Add(refusal.Reason);
        _recordedRefusals.Add(refusal);
    }

    private string? _firstAsyncRootCall;

    private bool _unlinkedRefused;

    /// <summary>
    /// Notes a chain call made on the train itself rather than on the result of an earlier call.
    /// </summary>
    /// <remarks>
    /// Every such call starts from the train's monad, so two of them are two chains unless the
    /// second is reached through the first. A synchronous call before the first junction step is
    /// fine: it has finished by the time the next statement runs. After a junction step that the
    /// body did not await, the next root call runs alongside that junction over the same Memory,
    /// which no replay of the declaration can show, so it is refused. Awaiting the chain first
    /// (<c>await Chain&lt;A&gt;(); Extract&lt;X, Y&gt;();</c>) keeps it one sequence.
    /// </remarks>
    internal void NoteRootCall(string call, bool startsAJunction)
    {
        if (_firstAsyncRootCall is not null && !_unlinkedRefused)
        {
            _unlinkedRefused = true;
            Refuse(
                $"Junctions() calls {call} as a separate statement after {_firstAsyncRootCall}, so "
                    + "the two start separate chains that run at the same time. Link them into one "
                    + "chain, for example Chain<A>().Chain<B>().Resolve()."
            );
        }

        if (startsAJunction)
            _firstAsyncRootCall ??= call;
    }

    /// <summary>
    /// Notes that the body awaited the chain it started, so the next root call follows it
    /// rather than running beside it.
    /// </summary>
    internal void NoteJoined() => _firstAsyncRootCall = null;
}

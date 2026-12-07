namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Names what answers one root field of a contract schema: a train for a query or a mutation, a
/// topic train for a subscription.
/// </summary>
/// <remarks>
/// A query or mutation field's arguments are the train's input: its members, by name, are the
/// field's arguments, except that a field whose only argument is an input object named
/// <c>input</c> takes that object as the train's input. The train's output is the field's answer,
/// its members read by name for the field type's fields and its enum members written in the
/// schema's <c>UPPER_SNAKE</c> spelling.
/// </remarks>
public sealed class ContractFieldBuilder
{
    private Type? _train;
    private Type? _topic;
    private Type? _answer;
    private string? _idempotencyPath;

    internal ContractFieldBuilder(string coordinate)
    {
        Coordinate = coordinate;
    }

    internal string Coordinate { get; }

    /// <summary>The train that answers this query or mutation field.</summary>
    /// <typeparam name="TTrain">The train's interface.</typeparam>
    public ContractFieldBuilder Train<TTrain>()
        where TTrain : class
    {
        _train = typeof(TTrain);
        return this;
    }

    /// <summary>
    /// Makes this mutation idempotent on the argument at <paramref name="argumentPath"/>
    /// (<c>input.idempotencyKey</c>, or <c>key</c> for a top-level argument): a second call by the
    /// same caller with the same key answers the first call's answer and runs nothing. Keys are
    /// kept 24 hours unless the host registers its own <see cref="IContractIdempotencyStore"/>.
    /// The caller is their principal id: the host is refused when the train is
    /// <c>[TraxAllowAnonymous]</c>, and a call by a caller with no principal id runs the train with
    /// no answer kept or read.
    /// </summary>
    /// <param name="argumentPath">The dotted path of the key among the field's arguments.</param>
    public ContractFieldBuilder Idempotent(string argumentPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(argumentPath);
        _idempotencyPath = argumentPath;
        return this;
    }

    /// <summary>
    /// The train that admits a subscriber to this subscription field: its input is the field's
    /// arguments, its output (a <see cref="string"/>) the topic the subscriber hears, sent with
    /// <c>ITopicEventSender</c>. Its <c>[TraxAuthorize]</c> rule, and any refusal it throws,
    /// decide who may subscribe; it runs again on the socket's re-check interval, and a subscriber
    /// it no longer admits is ended.
    /// </summary>
    /// <typeparam name="TTopicTrain">The topic train's interface.</typeparam>
    public ContractFieldBuilder Topic<TTopicTrain>()
        where TTopicTrain : class
    {
        _topic = typeof(TTopicTrain);
        return this;
    }

    /// <summary>
    /// Answers each event on a subscription's topic by running <typeparamref name="TTrain"/> for
    /// the subscriber, with the field's arguments as its input, so every subscriber receives the
    /// answer worked out for them (their own <c>actions</c>, say). A subscription field needs it:
    /// an event on the topic carries no data, so the answer comes from this train, and startup
    /// refuses a subscription field without one.
    /// </summary>
    /// <typeparam name="TTrain">The answering train's interface.</typeparam>
    public ContractFieldBuilder AnswerWith<TTrain>()
        where TTrain : class
    {
        _answer = typeof(TTrain);
        return this;
    }

    internal ContractField Build() => new(Coordinate, _train, _idempotencyPath, _topic, _answer);
}

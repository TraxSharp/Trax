namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// The message a host sends to a contract subscription's topic with
/// <c>ITopicEventSender.SendAsync(topic, new ContractTopicEvent())</c>. It carries no data: each
/// subscriber's answering train reads the answer afresh, with that subscriber's rights.
/// </summary>
/// <param name="Note">What changed, for the host's own logs; never sent to a subscriber.</param>
public sealed record ContractTopicEvent(string? Note = null);

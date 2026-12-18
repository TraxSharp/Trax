using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A trigger guarded by one guard and checked by another (<c>Also guarded by:</c>, the glossary's <c>checks</c>): the
/// scenarios refused because each fails say what the customer is told, and the derived edge carries the guard with its
/// message and the check with its own.
/// </summary>
public class CheckDerivationTests
{
    private const string Glossary = """
        {
          "version": 1,
          "actors": { "shopper": { "noun": "a shopper", "anyAuthenticated": true } },
          "machines": {
            "order": {
              "ownedBy": "shopper",
              "noun": "order",
              "start": "has an order",
              "initial": "Cart",
              "states": {
                "Cart": { "phrase": "is in the cart" },
                "Address": { "phrase": "has an address" }
              },
              "triggers": {
                "SetAddress": {
                  "phrase": "sends {subject} to {address} with {giftMessage}",
                  "input": [
                    { "name": "address", "type": "string", "nullable": false, "constraints": [] },
                    { "name": "giftMessage", "type": "string", "nullable": false, "constraints": [] }
                  ],
                  "guard": "hasAddress",
                  "checks": [ "shortGift" ]
                }
              },
              "guards": {
                "hasAddress": { "rule": { "rule": "nonEmpty", "source": "input", "field": "address" } },
                "shortGift": { "rule": { "rule": "length", "source": "input", "field": "giftMessage", "op": "lte", "value": 10 } }
              }
            }
          }
        }
        """;

    private const string Works = """
          Scenario: An address and a short gift message
            When Ada sends her order to "1 Main St" with "Hi Bo"
            Then Ada's order has an address
        """;

    private const string NoAddress = """
          Scenario: No address
            When Ada sends her order to "" with "Hi Bo"
            Then Ada is told "Give an address."
            And Ada's order is still in the cart
        """;

    private const string LongMessage = """
          Scenario: A gift message that is too long
            When Ada sends her order to "1 Main St" with "Happy birthday, Bo"
            Then Ada is told "A gift message is at most 10 characters."
            And Ada's order is still in the cart
        """;

    private static Task<Derived> Derive(params string[] scenarios) =>
        FeatureDerivation.DeriveAsync(
            Trax.StateMachine.Features.Glossary.Read(Glossary),
            [
                (
                    "order.feature",
                    "Feature: Ordering\n  Background:\n    Given Ada is a shopper\n    And Ada has an order\n\n"
                        + string.Join('\n', scenarios)
                ),
            ]
        );

    [Test]
    public async Task The_edge_carries_the_guard_and_the_check_each_with_its_message()
    {
        var derived = await Derive(Works, NoAddress, LongMessage).ConfigureAwait(false);

        derived.Problems.Should().BeEmpty();
        var edge = JsonNode
            .Parse(derived.Irs["order"])
            .NotNull()["transitions"]
            .NotNull()[0]
            .NotNull();
        edge["guardMessage"].NotNull().GetValue<string>().Should().Be("Give an address.");
        var checks = edge["checks"].NotNull().AsArray();
        checks.Should().ContainSingle();
        checks[0]
            .NotNull()["message"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("A gift message is at most 10 characters.");
    }

    [Test]
    public async Task A_check_no_scenario_is_refused_by_is_a_problem()
    {
        var derived = await Derive(Works, NoAddress).ConfigureAwait(false);

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("no scenario says what the customer is told when shortGift fails");
    }
}

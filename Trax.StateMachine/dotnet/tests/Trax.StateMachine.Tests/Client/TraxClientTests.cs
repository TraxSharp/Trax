using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Trax.Client;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Tests.Client;

/// <summary>
/// What <see cref="TraxHttpTransport"/> puts on the wire and how <see cref="TraxClient"/> reads it back: a document by
/// its id or its text, <see cref="Optional{T}"/> left out or sent as null, every refusal and failure as a value, and a
/// stream that is subscribed again after the socket drops it.
/// </summary>
public class TraxClientTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly TraxDocument<RunsVariables, RunsResult> Runs = new(
        "Runs",
        TraxOperationKind.Query,
        "trax_console_Runs_abc",
        "query Runs($take: Int!, $state: String) { operations { runs(take: $take, state: $state) { id } } }"
    );

    private static readonly TraxDocument<TraxNoVariables, ChangedResult> Changed = new(
        "Changed",
        TraxOperationKind.Subscription,
        "trax_console_Changed_abc",
        "subscription Changed { onDataChanged { domain } }"
    );

    public sealed record RunsVariables
    {
        [JsonPropertyName("take")]
        public required int Take { get; init; }

        [JsonPropertyName("state")]
        public Optional<string?> State { get; init; }
    }

    public sealed record RunsResult
    {
        [JsonPropertyName("operations")]
        public RunsOperations? Operations { get; init; }
    }

    public sealed record RunsOperations
    {
        [JsonPropertyName("runs")]
        public required IReadOnlyList<RunsRun> Runs { get; init; }
    }

    public sealed record RunsRun
    {
        [JsonPropertyName("id")]
        public required long Id { get; init; }
    }

    public sealed record ChangedResult
    {
        [JsonPropertyName("onDataChanged")]
        public required ChangedDomain OnDataChanged { get; init; }
    }

    public sealed record ChangedDomain
    {
        [JsonPropertyName("domain")]
        public required string Domain { get; init; }
    }

    [Test]
    public async Task A_document_with_an_id_goes_by_its_id_with_no_text()
    {
        var host = new Host("""{"data":{"operations":{"runs":[{"id":7}]}}}""");

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 5 });

        host.Bodies.Should().ContainSingle();
        host.Bodies[0]
            .ToJsonString()
            .Should()
            .Be("""{"id":"trax_console_Runs_abc","operationName":"Runs","variables":{"take":5}}""");
        answer.Succeeded.Should().BeTrue();
        answer
            .Data.NotNull()
            .Operations.NotNull()
            .Runs.Should()
            .ContainSingle()
            .Which.Id.Should()
            .Be(7);
    }

    [Test]
    public async Task A_document_the_host_did_not_register_goes_by_its_text()
    {
        var host = new Host("""{"data":{"operations":{"runs":[]}}}""");

        await Client(host, byId: _ => false).SendAsync(Runs, new RunsVariables { Take = 5 });

        host.Bodies[0]["query"].NotNull().GetValue<string>().Should().Be(Runs.Text);
        host.Bodies[0].ContainsKey("id").Should().BeFalse();
        host.Bodies[0]["operationName"].NotNull().GetValue<string>().Should().Be("Runs");
    }

    [Test]
    public async Task An_optional_left_out_is_not_sent_and_one_set_to_null_is()
    {
        var host = new Host("""{"data":{"operations":{"runs":[]}}}""");
        var client = Client(host);

        await client.SendAsync(Runs, new RunsVariables { Take = 1 });
        await client.SendAsync(Runs, new RunsVariables { Take = 1, State = null });
        await client.SendAsync(Runs, new RunsVariables { Take = 1, State = "FAILED" });

        host.Bodies.Select(b => b["variables"].NotNull().ToJsonString())
            .Should()
            .Equal(
                """{"take":1}""",
                """{"take":1,"state":null}""",
                """{"take":1,"state":"FAILED"}"""
            );
    }

    [Test]
    public async Task A_refusal_is_an_answer_with_its_code_whatever_the_status()
    {
        var host = new Host(
            """{"errors":[{"message":"Not registered here.","extensions":{"code":"CLIENT_OUTDATED"}}]}""",
            HttpStatusCode.BadRequest
        );

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer.Succeeded.Should().BeFalse();
        answer.Failure.Should().BeNull();
        answer.Code.Should().Be("CLIENT_OUTDATED");
        answer.Message.Should().Be("Not registered here.");
    }

    [Test]
    public async Task A_response_with_no_GraphQL_answer_is_a_transport_failure()
    {
        var host = new Host("<html>bad gateway</html>", HttpStatusCode.BadGateway);

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer.Failure.Should().NotBeNull();
        answer.Failure.NotNull().Status.Should().Be(502);
        answer.Code.Should().Be(TraxTransportFailure.Code);
    }

    [Test]
    public async Task A_status_that_is_not_success_with_data_and_no_errors_is_a_transport_failure()
    {
        var host = new Host(
            """{"data":{"operations":{"runs":[]}}}""",
            HttpStatusCode.InternalServerError
        );

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer
            .Failure.NotNull()
            .Status.Should()
            .Be(500, "the data of a failed response is not an answer");
        answer.Data.Should().BeNull();
    }

    // A 2xx with no data and no error is neither a result nor a refusal.
    [TestCase("""{"data":null}""")]
    [TestCase("""{"errors":[]}""")]
    [TestCase("""{"data":null,"errors":[]}""")]
    public async Task A_success_with_no_data_and_no_errors_is_a_transport_failure(string body)
    {
        var host = new Host(body);

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer.Failure.Should().NotBeNull();
        answer.Code.Should().Be(TraxTransportFailure.Code);
    }

    [Test]
    public async Task A_host_that_cannot_be_reached_is_a_transport_failure_not_an_exception()
    {
        var host = new Host(new HttpRequestException("Connection refused"));

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer.Failure.NotNull().Message.Should().Contain("Connection refused");
    }

    [Test]
    public async Task Data_that_does_not_fit_the_result_is_a_failure_not_an_exception()
    {
        var host = new Host("""{"data":{"operations":{"runs":[{"id":"not a number"}]}}}""");

        var answer = await Client(host).SendAsync(Runs, new RunsVariables { Take = 1 });

        answer.Failure.NotNull().Message.Should().Contain("does not fit");
    }

    [Test]
    public async Task A_document_with_a_result_path_reads_the_value_at_it()
    {
        var host = new Host("""{"data":{"machines":{"order":{"start":{"id":7}}}}}""");
        var start = new TraxDocument<TraxNoVariables, RunsRun>(
            "Start",
            TraxOperationKind.Mutation,
            "trax_machine_order_start_abc",
            "mutation Start { machines { order { start { id } } } }"
        )
        {
            ResultPath = ["machines", "order", "start"],
        };

        var answer = await Client(host).SendAsync(start, TraxNoVariables.Instance);

        answer.Succeeded.Should().BeTrue();
        answer.Data.NotNull().Id.Should().Be(7);
    }

    [TestCase("""{"data":{"machines":null}}""", false)]
    [TestCase("""{"data":{"machines":{"order":null}},"errors":[{"message":"No."}]}""", false)]
    [TestCase("""{"data":{"machines":[1]}}""", true)]
    public async Task A_null_on_the_result_path_is_no_data_and_anything_else_is_a_failure(
        string body,
        bool fails
    )
    {
        var host = new Host(body);
        var start = new TraxDocument<TraxNoVariables, RunsRun>(
            "Start",
            TraxOperationKind.Mutation,
            Id: null,
            "mutation Start { machines { order { start { id } } } }"
        )
        {
            ResultPath = ["machines", "order", "start"],
        };

        var answer = await Client(host).SendAsync(start, TraxNoVariables.Instance);

        answer.Data.Should().BeNull();
        answer.Succeeded.Should().BeFalse();
        (answer.Failure is not null).Should().Be(fails);
        if (fails)
            answer.Failure.NotNull().Message.Should().Contain("data.machines.order.start");
    }

    [Test]
    public async Task A_stream_reads_each_frame_at_the_result_path_and_ends_on_a_null_there()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedDomain>();
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new Host("{}")),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            )
        );
        var changed = new TraxDocument<TraxNoVariables, ChangedDomain>(
            "Changed",
            TraxOperationKind.Subscription,
            "trax_console_Changed_abc",
            "subscription Changed { onDataChanged { domain } }"
        )
        {
            ResultPath = ["onDataChanged"],
        };

        using var stream = client.Subscribe(changed, TraxNoVariables.Instance, events.Add);
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Next(
            (JsonObject)JsonNode.Parse("""{"data":{"onDataChanged":{"domain":"runs"}}}""").NotNull()
        );
        opened.Sink.Next(
            (JsonObject)JsonNode.Parse("""{"data":{"onDataChanged":null}}""").NotNull()
        );

        var seen = await events.Take(2);
        seen[0]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedDomain>.Next>()
            .Which.Data.Domain.Should()
            .Be("runs");
        seen[1]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedDomain>.Ended>()
            .Which.Failure.NotNull()
            .Message.Should()
            .Contain("data.onDataChanged");
        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task A_stream_the_socket_drops_is_subscribed_again_and_says_so()
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new Host("{}")),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            ),
            new TraxClientOptions { Time = time }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var first = await socket.Subscriptions.Take(Wait);
        first
            .Payload.ToJsonString()
            .Should()
            .Be("""{"id":"trax_console_Changed_abc","operationName":"Changed","variables":{}}""");
        first.Sink.Started();
        first.Sink.Next(Frame("WORK_QUEUE"));
        first.Sink.Error(
            new SocketClosedException("The socket was closed while subscribed.", 1006)
        );

        time.Advance(TimeSpan.FromSeconds(1));
        var second = await socket.Subscriptions.Take(Wait);
        second.Sink.Started();
        second.Sink.Next(Frame("DEAD_LETTER"));

        (await events.Take(4))
            .Should()
            .SatisfyRespectively(
                e =>
                    e.Should()
                        .BeOfType<TraxStreamEvent<ChangedResult>.Next>()
                        .Which.Data.OnDataChanged.Domain.Should()
                        .Be("WORK_QUEUE"),
                e => e.Should().BeOfType<TraxStreamEvent<ChangedResult>.Interrupted>(),
                e => e.Should().BeOfType<TraxStreamEvent<ChangedResult>.Resumed>(),
                e =>
                    e.Should()
                        .BeOfType<TraxStreamEvent<ChangedResult>.Next>()
                        .Which.Data.OnDataChanged.Domain.Should()
                        .Be("DEAD_LETTER")
            );
    }

    [Test]
    public async Task A_connection_the_host_refuses_ends_the_stream_instead_of_retrying()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new Host("{}")),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            )
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Error(new SocketClosedException("The socket was closed: 4403 Forbidden", 4403));

        var ended = (await events.Take(1)).Single();
        var failure = ended
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.NotNull();
        failure.Message.Should().Contain("4403");
        failure
            .CloseStatus.Should()
            .Be(4403, "a caller tells forbidden from unauthenticated by it");
        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task A_frame_with_errors_ends_the_stream_with_them()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new Host("{}")),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            )
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Next(
            (JsonObject)
                JsonNode
                    .Parse(
                        """{"errors":[{"message":"No.","extensions":{"code":"AUTH_NOT_AUTHORIZED"}}]}"""
                    )
                    .NotNull()
        );

        var ended = (await events.Take(1)).Single();
        ended
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Errors.Should()
            .ContainSingle()
            .Which.Code.Should()
            .Be("AUTH_NOT_AUTHORIZED");
        opened.Disposed.Should().BeTrue();
    }

    [TestCase("""{"data":null}""")]
    [TestCase("""{"data":null,"errors":[]}""")]
    public async Task A_frame_with_no_data_and_no_errors_ends_the_stream_with_a_failure(
        string frame
    )
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new Host("{}")),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            )
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Next((JsonObject)JsonNode.Parse(frame).NotNull());

        var ended = (await events.Take(1)).Single();
        ended
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.Should()
            .NotBeNull();
        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task A_refusal_and_a_completion_end_the_stream()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(Transport(socket));

        using var refused = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var first = await socket.Subscriptions.Take(Wait);
        first.Sink.Error(
            new SubscriptionErrorException(
                (JsonArray)
                    JsonNode
                        .Parse("""[{"message":"Not yours.","extensions":{"code":"FORBIDDEN"}}]""")
                        .NotNull()
            )
        );
        var refusal = (await events.Take(1)).Single();

        using var completed = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var second = await socket.Subscriptions.Take(Wait);
        second.Sink.Complete();
        var completion = (await events.Take(1)).Single();

        var refusalEnd = refusal.Should().BeOfType<TraxStreamEvent<ChangedResult>.Ended>().Subject;
        refusalEnd.Errors.Should().ContainSingle().Which.Code.Should().Be("FORBIDDEN");
        refusalEnd
            .Reason.Should()
            .Be(TraxStreamEndReason.Refused, "the host refused the subscribe");
        var ended = completion.Should().BeOfType<TraxStreamEvent<ChangedResult>.Ended>().Subject;
        ended.Errors.Should().BeEmpty();
        ended.Failure.Should().BeNull();
        ended.Reason.Should().Be(TraxStreamEndReason.Completed);
        first.Disposed.Should().BeTrue();
        second.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task A_refusal_with_no_errors_in_it_ends_the_stream_with_a_failure()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();

        using var stream = new TraxClient(Transport(socket)).Subscribe(
            Changed,
            TraxNoVariables.Instance,
            events.Add
        );
        (await socket.Subscriptions.Take(Wait)).Sink.Error(new SubscriptionErrorException([]));

        var ended = (await events.Take(1)).Single();
        ended
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.Should()
            .NotBeNull("an end with neither errors nor a failure reads as the host completing it");
    }

    [Test]
    public async Task A_stream_that_cannot_be_subscribed_again_ends_as_lost_after_the_most_tries()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions
            {
                ResubscribeDelays = [TimeSpan.FromMilliseconds(1)],
                MaxResubscribeAttempts = 1,
            }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var first = await socket.Subscriptions.Take(Wait);
        first.Sink.Started();
        first.Sink.Error(new SocketClosedException("dropped", 1006));
        // The one try delivers a frame, so the count starts over: the next drop is tried again.
        var second = await socket.Subscriptions.Take(Wait);
        second.Sink.Started();
        second.Sink.Next(Frame("WORK_QUEUE"));
        second.Sink.Error(new SocketClosedException("dropped", 1006));
        var third = await socket.Subscriptions.Take(Wait);
        third.Sink.Error(new SocketClosedException("not acknowledged", 1006));

        var taken = await events.Take(4);
        taken
            .Select(e => e.GetType().Name)
            .Should()
            .Equal("Interrupted", "Resumed", "Next", "Interrupted");
        var lost = (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Subject;
        lost.Reason.Should().Be(TraxStreamEndReason.Lost);
        lost.Failure.NotNull().Message.Should().Contain("not acknowledged");
        (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200)))
            .Should()
            .BeNull("a lost stream is not subscribed again");
    }

    [Test]
    public async Task A_subscription_that_starts_and_drops_before_a_frame_counts_toward_the_most_tries()
    {
        // A host that acknowledges the socket and takes every subscribe, then drops it before a frame, has delivered
        // nothing: the subscription starting does not start the count over.
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions
            {
                ResubscribeDelays = [TimeSpan.FromMilliseconds(1)],
                MaxResubscribeAttempts = 1,
            }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var first = await socket.Subscriptions.Take(Wait);
        first.Sink.Started();
        first.Sink.Error(new SocketClosedException("dropped", 1006));
        var second = await socket.Subscriptions.Take(Wait);
        second.Sink.Started();
        second.Sink.Error(new SocketClosedException("dropped again", 1006));

        var taken = await events.Take(3);
        taken.Select(e => e.GetType().Name).Should().Equal("Interrupted", "Resumed", "Ended");
        taken[2]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Lost);
        (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200)))
            .Should()
            .BeNull("a lost stream is not subscribed again");
    }

    [Test]
    public async Task Null_most_tries_subscribes_again_for_as_long_as_the_stream_is_followed()
    {
        var socket = new HandSocket();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions
            {
                ResubscribeDelays = [TimeSpan.FromMilliseconds(1)],
                MaxResubscribeAttempts = null,
            }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });

        // Well past the default five.
        for (var i = 0; i < 20; i++)
            (await socket.Subscriptions.Take(Wait)).Sink.Error(
                new SocketClosedException("not acknowledged", 1006)
            );

        (await socket.Subscriptions.Take(Wait)).Should().NotBeNull();
    }

    [Test]
    public async Task Zero_most_tries_ends_the_stream_as_lost_at_the_first_drop()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { MaxResubscribeAttempts = 0 }
        ).Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        (await socket.Subscriptions.Take(Wait)).Sink.Error(
            new SocketClosedException("dropped", 1006)
        );

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Lost);
    }

    [Test]
    public void Most_tries_below_zero_are_refused_when_the_client_is_built()
    {
        var act = () =>
            new TraxClient(
                Transport(new HandSocket()),
                new TraxClientOptions { MaxResubscribeAttempts = -1 }
            );

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void The_most_tries_are_five_unless_set()
    {
        new TraxClientOptions().MaxResubscribeAttempts.Should().Be(5);
        TraxClient.DefaultMaxResubscribeAttempts.Should().Be(5);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void A_subscription_buffer_below_one_is_refused_when_the_client_is_built(int size)
    {
        var act = () =>
            new TraxClient(
                Transport(new HandSocket()),
                new TraxClientOptions { SubscriptionBufferSize = size }
            );

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void A_subscription_buffer_of_int_max_value_is_refused_when_the_client_is_built()
    {
        var act = () =>
            new TraxClient(
                Transport(new HandSocket()),
                new TraxClientOptions { SubscriptionBufferSize = int.MaxValue }
            );

        act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*subscription buffer*");
    }

    [Test]
    public async Task A_loop_that_falls_past_the_buffer_reads_the_events_held_then_the_stream_ends_as_lost()
    {
        var socket = new HandSocket();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { SubscriptionBufferSize = 2 }
        );
        var stream = client.SubscribeAsync(Changed, TraxNoVariables.Instance).GetAsyncEnumerator();
        await using var disposal = stream.ConfigureAwait(false);

        var first = stream.MoveNextAsync();
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Started();
        opened.Sink.Next(Frame("A"));
        (await first).Should().BeTrue();
        // The loop does not read: B and C fill the buffer, D does not fit, and E comes after the end.
        foreach (var domain in new[] { "B", "C", "D", "E" })
            opened.Sink.Next(Frame(domain));

        opened.Disposed.Should().BeTrue("a stream that fell behind is closed at once");
        var events = new List<TraxStreamEvent<ChangedResult>> { stream.Current };
        while (await stream.MoveNextAsync())
            events.Add(stream.Current);
        events
            .OfType<TraxStreamEvent<ChangedResult>.Next>()
            .Select(e => e.Data.OnDataChanged.Domain)
            .Should()
            .Equal("A", "B", "C");
        var ended = events[^1].Should().BeOfType<TraxStreamEvent<ChangedResult>.Ended>().Subject;
        ended.Reason.Should().Be(TraxStreamEndReason.Lost);
        ended.Failure.NotNull().Message.Should().Contain("2 events behind");
    }

    [Test]
    public async Task A_loop_that_keeps_up_reads_more_events_than_the_buffer_holds()
    {
        var socket = new HandSocket();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { SubscriptionBufferSize = 1 }
        );
        var stream = client.SubscribeAsync(Changed, TraxNoVariables.Instance).GetAsyncEnumerator();
        await using var disposal = stream.ConfigureAwait(false);

        var next = stream.MoveNextAsync();
        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Started();
        var read = new List<string>();
        foreach (var domain in new[] { "A", "B", "C", "D" })
        {
            opened.Sink.Next(Frame(domain));
            (await next).Should().BeTrue();
            read.Add(
                stream
                    .Current.Should()
                    .BeOfType<TraxStreamEvent<ChangedResult>.Next>()
                    .Which.Data.OnDataChanged.Domain
            );
            next = stream.MoveNextAsync();
        }
        opened.Sink.Complete();

        (await next).Should().BeTrue();
        stream
            .Current.Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Completed);
        read.Should().Equal("A", "B", "C", "D");
    }

    [Test]
    public async Task A_stream_read_with_await_foreach_ends_after_its_ended_event()
    {
        var socket = new HandSocket();
        var client = new TraxClient(Transport(socket));
        var read = Task.Run(async () =>
        {
            var events = new List<TraxStreamEvent<ChangedResult>>();
            await foreach (
                var e in client
                    .SubscribeAsync(Changed, TraxNoVariables.Instance)
                    .ConfigureAwait(false)
            )
                events.Add(e);
            return events;
        });

        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Started();
        opened.Sink.Next(Frame("WORK_QUEUE"));
        opened.Sink.Complete();

        (await read.WaitAsync(Wait, TimeProvider.System))
            .Select(e => e.GetType().Name)
            .Should()
            .Equal("Next", "Ended");
        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task Leaving_an_await_foreach_early_ends_the_subscription()
    {
        var socket = new HandSocket();
        var client = new TraxClient(Transport(socket));
        var read = Task.Run(async () =>
        {
            await foreach (
                var e in client
                    .SubscribeAsync(Changed, TraxNoVariables.Instance)
                    .ConfigureAwait(false)
            )
                if (e is TraxStreamEvent<ChangedResult>.Next)
                    break;
        });

        var opened = await socket.Subscriptions.Take(Wait);
        opened.Sink.Started();
        opened.Sink.Next(Frame("WORK_QUEUE"));
        await read.WaitAsync(Wait, TimeProvider.System);

        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task Cancelling_an_await_foreach_throws_and_ends_the_subscription()
    {
        var socket = new HandSocket();
        var client = new TraxClient(Transport(socket));
        using var cancel = new CancellationTokenSource();
        using var guard = new CancellationTokenSource(Wait);
        var read = Task.Run(
            async () =>
            {
                await foreach (
                    var _ in client
                        .SubscribeAsync(Changed, TraxNoVariables.Instance, cancel.Token)
                        .ConfigureAwait(false)
                ) { }
            },
            CancellationToken.None
        );

        var opened = await socket.Subscriptions.Take(Wait);
        await cancel.CancelAsync();

        await FluentActions
            .Awaiting(() => read.WaitAsync(guard.Token))
            .Should()
            .ThrowAsync<OperationCanceledException>();
        opened.Disposed.Should().BeTrue();
    }

    [Test]
    public void SubscribeAsync_refuses_a_document_that_is_not_a_subscription_before_it_is_read()
    {
        var client = new TraxClient(Transport(new HandSocket()));

        var act = () => client.SubscribeAsync(Runs, new RunsVariables { Take = 1 });

        act.Should().Throw<ArgumentException>().WithMessage("*not a subscription*");
    }

    [Test]
    public async Task A_transport_with_no_socket_ends_the_stream_at_once()
    {
        var events = new EventLog<ChangedResult>();

        using var stream = Client(new Host("{}"))
            .Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.NotNull()
            .Message.Should()
            .Contain("no socket");
    }

    [Test]
    public async Task Any_other_error_is_an_interruption_whatever_its_type()
    {
        var socket = new HandSocket();
        var events = new EventLog<ChangedResult>();

        using var stream = new TraxClient(Transport(socket)).Subscribe(
            Changed,
            TraxNoVariables.Instance,
            events.Add
        );
        (await socket.Subscriptions.Take(Wait)).Sink.Error(
            new InvalidOperationException("a malformed frame")
        );

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Interrupted>();
    }

    [Test]
    public async Task The_resubscribe_delays_step_up_and_start_over_once_a_subscription_delivers()
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        // Every wait drawn as 0: the whole step.
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time, Random = () => 0.0 }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });
        var current = await socket.Subscriptions.Take(Wait);

        // Dropped before it started, three times: 1, 2, then 5 seconds, the last repeating.
        foreach (var delay in new[] { 1, 2, 5, 5 })
        {
            current.Sink.Error(new IOException("dropped"));
            time.Advance(TimeSpan.FromSeconds(delay) - TimeSpan.FromMilliseconds(1));
            (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200)))
                .Should()
                .BeNull(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the {delay} second delay has not passed"
                    )
                );
            time.Advance(TimeSpan.FromMilliseconds(1));
            current = await socket.Subscriptions.Take(Wait);
        }

        // Delivered a frame: the next drop waits the first delay again.
        current.Sink.Started();
        current.Sink.Next(Frame("WORK_QUEUE"));
        current.Sink.Error(new IOException("dropped"));
        time.Advance(TimeSpan.FromSeconds(1));
        (await socket.Subscriptions.Take(Wait)).Should().NotBeNull();
    }

    [Test]
    public async Task A_subscription_that_starts_and_drops_before_a_frame_keeps_stepping_up_the_delays()
    {
        // A host that accepts every subscribe and drops it at once would otherwise be subscribed again every second.
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time, Random = () => 0.0 }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });
        var current = await socket.Subscriptions.Take(Wait);
        current.Sink.Error(new IOException("dropped"));
        time.Advance(TimeSpan.FromSeconds(1));
        current = await socket.Subscriptions.Take(Wait);

        current.Sink.Started();
        current.Sink.Error(new IOException("dropped"));

        time.Advance(TimeSpan.FromSeconds(1));
        (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200)))
            .Should()
            .BeNull("the two second delay has not passed");
        time.Advance(TimeSpan.FromSeconds(1));
        (await socket.Subscriptions.Take(Wait)).Should().NotBeNull();
    }

    // Each wait is drawn uniformly between half the step and the whole of it, so streams a host dropped together do not
    // all come back together.
    [TestCase(0.0, 1000)]
    [TestCase(0.5, 750)]
    [TestCase(1.0, 500)]
    public async Task Each_resubscribe_delay_is_drawn_between_half_its_step_and_the_whole(
        double drawn,
        int milliseconds
    )
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time, Random = () => drawn }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });

        (await socket.Subscriptions.Take(Wait)).Sink.Error(new IOException("dropped"));
        time.Advance(TimeSpan.FromMilliseconds(milliseconds - 1));
        (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200)))
            .Should()
            .BeNull(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the {milliseconds} ms wait has not passed"
                )
            );
        time.Advance(TimeSpan.FromMilliseconds(1));

        (await socket.Subscriptions.Take(Wait)).Should().NotBeNull();
    }

    [Test]
    public async Task A_resubscribe_delay_lets_go_of_its_timer_once_it_ends_and_once_the_stream_is_disposed()
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time, Random = () => 0.0 }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });

        (await socket.Subscriptions.Take(Wait)).Sink.Error(new IOException("dropped"));
        var ended = PendingTimer(stream).NotNull();
        time.Advance(TimeSpan.FromSeconds(1));
        (await socket.Subscriptions.Take(Wait)).Sink.Error(new IOException("dropped"));
        var pending = PendingTimer(stream).NotNull();
        stream.Dispose();

        // A source is cancelled at once and disposed once its callbacks ran, on the thread pool.
        SpinWait
            .SpinUntil(() => IsDisposed(ended), Wait)
            .Should()
            .BeTrue("its delay ended and the stream was subscribed again");
        SpinWait
            .SpinUntil(() => IsDisposed(pending), Wait)
            .Should()
            .BeTrue("the stream was disposed while it was pending");
    }

    // The source of the resubscribe delay pending now, read from the stream's private field.
    private static CancellationTokenSource? PendingTimer(IDisposable stream) =>
        (CancellationTokenSource?)
            stream
                .GetType()
                .GetField(
                    "_timer",
                    System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Instance
                )
                .NotNull()
                .GetValue(stream);

    private static bool IsDisposed(CancellationTokenSource source)
    {
        try
        {
            _ = source.Token;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    [TestCase(4408)]
    [TestCase(4429)]
    [TestCase(4400)]
    public async Task A_socket_closed_with_a_code_other_than_4401_or_4403_is_subscribed_again(
        int closeStatus
    )
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        var events = new EventLog<ChangedResult>();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time }
        ).Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        var first = await socket.Subscriptions.Take(Wait);

        first.Sink.Error(new SocketClosedException("The socket was closed.", closeStatus));

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Interrupted>();
        time.Advance(TimeSpan.FromSeconds(1));
        (await socket.Subscriptions.Take(Wait)).Should().NotBeSameAs(first);
    }

    [Test]
    public async Task A_resubscribe_whose_subscribe_throws_ends_the_stream_with_a_failure()
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        var events = new EventLog<ChangedResult>();
        using var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time, ResubscribeDelays = [TimeSpan.FromSeconds(1)] }
        ).Subscribe(Changed, TraxNoVariables.Instance, events.Add);
        (await socket.Subscriptions.Take(Wait)).Sink.Error(new IOException("dropped"));
        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Interrupted>();
        socket.Throws = new ObjectDisposedException("socket");

        time.Advance(TimeSpan.FromSeconds(1));

        var ended = (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Subject;
        ended.Errors.Should().BeEmpty();
        ended.Failure.NotNull().Message.Should().Contain("socket");
    }

    [Test]
    public async Task Disposing_the_handle_cancels_a_pending_resubscribe()
    {
        var socket = new HandSocket();
        var time = new FakeTimeProvider();
        var stream = new TraxClient(
            Transport(socket),
            new TraxClientOptions { Time = time }
        ).Subscribe(Changed, TraxNoVariables.Instance, _ => { });
        (await socket.Subscriptions.Take(Wait)).Sink.Error(new IOException("dropped"));

        stream.Dispose();
        time.Advance(TimeSpan.FromMinutes(1));

        (await socket.Subscriptions.TryTake(TimeSpan.FromMilliseconds(200))).Should().BeNull();
    }

    [Test]
    public async Task A_handler_that_throws_ends_its_stream_with_the_exception_and_no_other()
    {
        var socket = new HandSocket();
        var client = new TraxClient(Transport(socket));
        var broken = new EventLog<ChangedResult>();
        var healthy = new EventLog<ChangedResult>();

        using var a = client.Subscribe(
            Changed,
            TraxNoVariables.Instance,
            e =>
            {
                broken.Add(e);
                if (e is TraxStreamEvent<ChangedResult>.Next)
                    throw new InvalidOperationException("handler bug");
            }
        );
        var first = await socket.Subscriptions.Take(Wait);
        using var b = client.Subscribe(Changed, TraxNoVariables.Instance, healthy.Add);
        var second = await socket.Subscriptions.Take(Wait);
        first.Sink.Next(Frame("A"));
        second.Sink.Next(Frame("B"));
        (await broken.Take(2))[^1]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.NotNull()
            .Message.Should()
            .Contain("handler bug");
        first.Disposed.Should().BeTrue();
        (await healthy.Take(1)).Single().Should().BeOfType<TraxStreamEvent<ChangedResult>.Next>();
        second.Disposed.Should().BeFalse();
    }

    [Test]
    public async Task A_stream_over_a_real_socket_resumes_before_the_first_frame_after_a_drop()
    {
        // Each connection answers its subscribe at once and then drops, racing the socket's Started.
        Func<WirePeer, Task> drop = async peer =>
        {
            await peer.AckAsync().ConfigureAwait(false);
            await peer.NextAsync(await peer.SubscribedAsync().ConfigureAwait(false), Frame("X"))
                .ConfigureAwait(false);
            peer.Drop();
        };
        var host = new WireHost(
            drop,
            drop,
            drop,
            drop,
            drop,
            async peer =>
            {
                await peer.AckAsync().ConfigureAwait(false);
                await peer.NextAsync(await peer.SubscribedAsync().ConfigureAwait(false), Frame("X"))
                    .ConfigureAwait(false);
                await peer.GoneAsync().ConfigureAwait(false);
            }
        );
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { ResubscribeDelays = [TimeSpan.FromMilliseconds(10)] }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        var kinds = (await events.Take(1 + 5 * 3)).Select(e => e.GetType().Name).ToList();
        kinds
            .Should()
            .Equal(
                new[] { "Next" }.Concat(
                    Enumerable
                        .Repeat(new[] { "Interrupted", "Resumed", "Next" }, 5)
                        .SelectMany(x => x)
                )
            );
    }

    [Test]
    public async Task An_upgrade_the_host_refuses_ends_the_stream_instead_of_retrying()
    {
        var host = new WireHost(peer => peer.RefuseAsync(401, "Unauthorized"));
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { ResubscribeDelays = [TimeSpan.FromMilliseconds(10)] }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.NotNull()
            .Status.Should()
            .Be(401);
        // negative-wait: a retry would have connected again within the 10 ms delay.
        await Task.Delay(300);
        host.Connections.Should().Be(1);
    }

    [Test]
    public async Task A_malformed_frame_interrupts_the_stream_and_it_resumes_on_a_new_connection()
    {
        var host = new WireHost(
            async peer =>
            {
                await peer.AckAsync().ConfigureAwait(false);
                await peer.SubscribedAsync().ConfigureAwait(false);
                await peer.SendAsync("""{"type":5}""").ConfigureAwait(false);
                await peer.GoneAsync().ConfigureAwait(false);
            },
            async peer =>
            {
                await peer.AckAsync().ConfigureAwait(false);
                await peer.NextAsync(
                        await peer.SubscribedAsync().ConfigureAwait(false),
                        Frame("DEAD_LETTER")
                    )
                    .ConfigureAwait(false);
                await peer.GoneAsync().ConfigureAwait(false);
            }
        );
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { ResubscribeDelays = [TimeSpan.FromMilliseconds(10)] }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        (await events.Take(3))
            .Select(e => e.GetType().Name)
            .Should()
            .Equal("Interrupted", "Resumed", "Next");
    }

    [Test]
    public async Task A_frame_with_a_member_given_twice_ends_the_stream_instead_of_retrying()
    {
        var host = new WireHost(async peer =>
        {
            await peer.AckAsync().ConfigureAwait(false);
            var id = await peer.SubscribedAsync().ConfigureAwait(false);
            await peer.SendAsync(
                    $"{{\"type\":\"next\",\"id\":\"{id}\",\"payload\":"
                        + """{"data":null,"data":{"onDataChanged":{"domain":"A"}}}}"""
                )
                .ConfigureAwait(false);
            await peer.GoneAsync().ConfigureAwait(false);
        });
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();
        var client = new TraxClient(
            Transport(socket),
            new TraxClientOptions { ResubscribeDelays = [TimeSpan.FromMilliseconds(10)] }
        );

        using var stream = client.Subscribe(Changed, TraxNoVariables.Instance, events.Add);

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.NotNull()
            .Message.Should()
            .Contain("not a GraphQL result");
        // negative-wait: a retry would have connected again within the 10 ms delay.
        await Task.Delay(300);
        host.Connections.Should().Be(1);
    }

    [Test]
    public async Task An_error_whose_errors_cannot_be_read_ends_the_stream_with_a_failure()
    {
        var host = new WireHost(async peer =>
        {
            await peer.AckAsync().ConfigureAwait(false);
            var id = await peer.SubscribedAsync().ConfigureAwait(false);
            await peer.SendAsync(
                    $$$"""{"type":"error","id":"{{{id}}}","payload":[{"message":"m","extensions":{"code":"A","code":"B"}}]}"""
                )
                .ConfigureAwait(false);
            await peer.GoneAsync().ConfigureAwait(false);
        });
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();

        using var stream = new TraxClient(Transport(socket)).Subscribe(
            Changed,
            TraxNoVariables.Instance,
            events.Add
        );

        var ended = (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Subject;
        ended.Errors.Should().BeEmpty();
        ended.Failure.Should().NotBeNull();
    }

    [Test]
    public async Task An_error_with_no_errors_over_a_real_socket_ends_the_stream()
    {
        var host = new WireHost(async peer =>
        {
            await peer.AckAsync().ConfigureAwait(false);
            var id = await peer.SubscribedAsync().ConfigureAwait(false);
            await peer.SendAsync($$"""{"type":"error","id":"{{id}}","payload":[]}""")
                .ConfigureAwait(false);
            await peer.GoneAsync().ConfigureAwait(false);
        });
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);
        var events = new EventLog<ChangedResult>();

        using var stream = new TraxClient(Transport(socket)).Subscribe(
            Changed,
            TraxNoVariables.Instance,
            events.Add
        );

        (await events.Take(1))
            .Single()
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Failure.Should()
            .NotBeNull();
    }

    [Test]
    public async Task Data_the_options_cannot_read_at_all_is_a_failure_not_an_exception()
    {
        var host = new Host("""{"data":{"shape":1}}""");
        var document = new TraxDocument<TraxNoVariables, Unreadable>(
            "Shape",
            TraxOperationKind.Query,
            Id: null,
            "query Shape { shape }"
        );

        var answer = await Client(host).SendAsync(document, TraxNoVariables.Instance);

        answer.Failure.NotNull().Message.Should().Contain("does not fit");
    }

    public sealed record Unreadable
    {
        // An interface: System.Text.Json refuses to read one (NotSupportedException).
        [JsonPropertyName("shape")]
        public IComparable? Shape { get; init; }
    }

    [Test]
    public async Task Variables_that_cannot_be_written_throw_before_anything_is_sent()
    {
        var host = new Host("{}");
        var document = new TraxDocument<int, RunsResult>(
            "Runs",
            TraxOperationKind.Query,
            Id: null,
            "query Runs { x }"
        );

        var send = () => Client(host).SendAsync(document, 5);

        await send.Should().ThrowAsync<ArgumentException>().WithMessage("*JSON object*");
        host.Bodies.Should().BeEmpty();
    }

    [Test]
    public async Task Variables_the_serializer_refuses_throw_before_anything_is_sent()
    {
        var host = new Host("{}");
        var document = new TraxDocument<Unwritable, RunsResult>(
            "Runs",
            TraxOperationKind.Query,
            Id: null,
            "query Runs { x }"
        );

        var send = () => Client(host).SendAsync(document, new Unwritable());

        (await send.Should().ThrowAsync<ArgumentException>())
            .WithMessage("*could not be written*")
            .WithInnerException<NotSupportedException>();
        host.Bodies.Should().BeEmpty();
    }

    public sealed record Unwritable
    {
        // System.Text.Json refuses to write a Type (NotSupportedException).
        [JsonPropertyName("kind")]
        public Type Kind { get; init; } = typeof(int);
    }

    [Test]
    public async Task A_document_with_no_id_goes_by_its_text_whatever_ById_says()
    {
        var host = new Host("""{"data":{"operations":{"runs":[]}}}""");
        var document = Runs with { Id = null };

        await Client(host, byId: _ => true).SendAsync(document, new RunsVariables { Take = 1 });

        host.Bodies[0].ContainsKey("id").Should().BeFalse();
        host.Bodies[0]["query"].NotNull().GetValue<string>().Should().Be(Runs.Text);
    }

    // ── Optional<T> with options of the caller's own ─────────────────────────────────────────────

    public sealed record JobVariables
    {
        [JsonPropertyName("maxActiveJobs")]
        public Optional<int> MaxActiveJobs { get; init; }

        [JsonPropertyName("note")]
        public Optional<string?> Note { get; init; }
    }

    public sealed record JobResult
    {
        [JsonPropertyName("maxActiveJobs")]
        public Optional<int?> MaxActiveJobs { get; init; }

        [JsonPropertyName("note")]
        public Optional<string?> Note { get; init; }
    }

    private static readonly TraxDocument<JobVariables, JobResult> Job = new(
        "Job",
        TraxOperationKind.Mutation,
        Id: null,
        "mutation Job($maxActiveJobs: Int, $note: String) { x }"
    );

    private static IEnumerable<TestCaseData> CallersOptions()
    {
        yield return new TestCaseData(
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                RespectNullableAnnotations = false,
                RespectRequiredConstructorParameters = false,
                Converters = { new JsonStringEnumConverter() },
            }
        ).SetName("Optional_with_options_of_the_callers_own");
        yield return new TestCaseData(
            new JsonSerializerOptions
            {
                RespectNullableAnnotations = false,
                RespectRequiredConstructorParameters = false,
                TypeInfoResolver = OptionalTestJson.Default,
            }
        ).SetName("Optional_with_a_source_generated_context");
    }

    [TestCaseSource(nameof(CallersOptions))]
    public async Task An_unset_optional_is_left_out_with_any_options(JsonSerializerOptions json)
    {
        var host = new Host("""{"data":{"note":null}}""");
        var client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(host),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                }
            ),
            new TraxClientOptions { Json = json }
        );

        await client.SendAsync(Job, new JobVariables());
        await client.SendAsync(Job, new JobVariables { MaxActiveJobs = 0, Note = null });
        var answer = await client.SendAsync(Job, new JobVariables { MaxActiveJobs = 3 });

        host.Bodies.Select(b => b["variables"].NotNull().ToJsonString())
            .Should()
            .Equal("""{}""", """{"maxActiveJobs":0,"note":null}""", """{"maxActiveJobs":3}""");
        answer.Data.NotNull().MaxActiveJobs.HasValue.Should().BeFalse("it was absent");
        answer.Data.Note.HasValue.Should().BeTrue("it was null, which is a value");
        answer.Data.Note.Value.Should().BeNull();
    }

    private static JsonObject Frame(string domain) =>
        new()
        {
            ["data"] = new JsonObject
            {
                ["onDataChanged"] = new JsonObject { ["domain"] = domain },
            },
        };

    private static TraxHttpTransport Transport(ISubscriptionSocket socket) =>
        new(
            new TraxHttpTransportOptions
            {
                Http = new HttpClient(new Host("{}")),
                HandlerFollowsNoRedirects = true,
                Endpoint = new Uri("https://host/trax/graphql"),
                Socket = socket,
            }
        );

    private static TraxClient Client(Host host, Func<TraxDocument, bool>? byId = null) =>
        new(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(host),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    ById = byId,
                }
            )
        );

    // A host that answers every POST with one body, and keeps what it was sent.
    private sealed class Host : HttpMessageHandler
    {
        private readonly string? _answer;
        private readonly HttpStatusCode _status;
        private readonly Exception? _error;

        public Host(string answer, HttpStatusCode status = HttpStatusCode.OK)
        {
            _answer = answer;
            _status = status;
        }

        public Host(Exception error) => _error = error;

        public List<JsonObject> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Bodies.Add(
                (JsonObject)
                    JsonNode
                        .Parse(
                            await request
                                .Content.NotNull()
                                .ReadAsStringAsync(cancellationToken)
                                .ConfigureAwait(false)
                        )
                        .NotNull()
            );
            if (_error is not null)
                throw _error;
            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_answer.NotNull(), Encoding.UTF8, "application/json"),
            };
        }
    }

    // A socket each subscription is handed to the test through.
    private sealed class HandSocket : ISubscriptionSocket
    {
        public Signals<Opened> Subscriptions { get; } = new();

        // Thrown by every subscribe from now on, as a custom socket's bug would be.
        public Exception? Throws { get; set; }

        public IDisposable Subscribe(JsonObject payload, ISubscriptionSink sink)
        {
            if (Throws is not null)
                throw Throws;
            var opened = new Opened(payload, sink);
            Subscriptions.Add(opened);
            return opened;
        }
    }

    private sealed class Opened(JsonObject payload, ISubscriptionSink sink) : IDisposable
    {
        public JsonObject Payload { get; } = payload;
        public ISubscriptionSink Sink { get; } = sink;
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    // Items a test awaits items from, so every wait is on a signal.
    private sealed class Signals<T>
    {
        private readonly System.Threading.Channels.Channel<T> _items =
            System.Threading.Channels.Channel.CreateUnbounded<T>();

        public void Add(T item) => _items.Writer.TryWrite(item);

        public async Task<T> Take(TimeSpan wait)
        {
            using var timeout = new CancellationTokenSource(wait);
            return await _items.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
        }

        // The next item, or default when none comes within the wait.
        public async Task<T?> TryTake(TimeSpan wait)
        {
            try
            {
                return await Take(wait).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return default;
            }
        }
    }

    private sealed class EventLog<T>
    {
        private readonly Signals<TraxStreamEvent<T>> _events = new();

        public void Add(TraxStreamEvent<T> e) => _events.Add(e);

        public async Task<IReadOnlyList<TraxStreamEvent<T>>> Take(int count)
        {
            var taken = new List<TraxStreamEvent<T>>();
            for (var i = 0; i < count; i++)
                taken.Add(await _events.Take(Wait).ConfigureAwait(false));
            return taken;
        }
    }
}

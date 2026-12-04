using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Client;
using Trax.StateMachine.Tests.Fakes;

namespace Trax.StateMachine.Tests.Client;

/// <summary>
/// What a <see cref="ServerMachineController"/> sends, and when a send settles: only a declared event goes out, and
/// every send settles, whatever the server answered before it.
/// </summary>
public class ClientSendTests
{
    // How long a test waits for the controller before it fails; every wait here is on a signal, never a duration.
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly ClientManifestMachine Turnstile = new()
    {
        Id = "turnstile",
        IrHash = MachinePredictor.For(DeclarativeTurnstile.Built).IrHash,
        Ir = (JsonObject)JsonNode.Parse(IrExporter.Export(DeclarativeTurnstile.Built)).NotNull(),
    };

    private static ServerSnapshot At(long? revision, string state, JsonObject? context = null) =>
        new()
        {
            Revision = revision,
            State = state,
            Context = context ?? [],
            DueAtKnown = true,
        };

    [TestCase("Discard")]
    [TestCase("Start")]
    [TestCase("Get")]
    [TestCase("Changed")]
    [TestCase("Nope")]
    public async Task A_trigger_the_machine_does_not_declare_is_refused_and_never_sent(
        string trigger
    )
    {
        var server = new HandServer();
        using var controller = Open(server, MachinePredictor.FromIr(Turnstile));
        await server.Answer(controller, ServerAnswer.Of(At(1, "Locked")));

        var outcome = await controller.SendAsync(trigger).WaitAsync(Wait, TimeProvider.System);

        outcome
            .Should()
            .BeOfType<SendOutcome.Refused>()
            .Which.Problem.Code.Should()
            .Be("NO_TRANSITION");
        controller.View.Status.Should().Be(MachineStatus.Ready);
        // The next event goes out, so nothing the refused one could have sent is still waiting.
        var push = controller.SendAsync("Coin", new JsonObject { ["coin"] = "quarter" });
        (await server.Events.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System))
            .Trigger.Should()
            .Be("Coin");
        server.Events.Reader.TryRead(out _).Should().BeFalse();
        push.IsCompleted.Should().BeFalse();
    }

    [Test]
    public async Task Outcomes_and_timers_are_refused_with_the_engines_code_and_never_sent()
    {
        var machine = new ClientManifestMachine
        {
            Id = "turnstile",
            IrHash = "unchecked",
            Ir = Declaring(
                outcomes: new JsonObject { ["Locked.done"] = new JsonObject() },
                timers: [new JsonObject { ["state"] = "Unlocked", ["trigger"] = "Unlocked.after" }]
            ),
        };
        var server = new HandServer();
        using var controller = new ServerMachineController(
            new ServerMachineOptions
            {
                Machine = machine,
                Server = server,
                Id = "i-1",
            }
        );
        await server.Answer(controller, ServerAnswer.Of(At(1, "Locked")));

        var outcome = await controller
            .SendAsync("Locked.done")
            .WaitAsync(Wait, TimeProvider.System);
        var timer = await controller
            .SendAsync("Unlocked.after")
            .WaitAsync(Wait, TimeProvider.System);

        outcome
            .Should()
            .BeOfType<SendOutcome.Refused>()
            .Which.Problem.Code.Should()
            .Be("OUTCOME_BOUND");
        timer
            .Should()
            .BeOfType<SendOutcome.Refused>()
            .Which.Problem.Code.Should()
            .Be("TIMER_BOUND");
        server.Events.Reader.TryRead(out _).Should().BeFalse();
    }

    [TestCase("Discard")]
    [TestCase("Get")]
    [TestCase("Start")]
    [TestCase("Changed")]
    [TestCase("Nope")]
    public async Task The_server_never_sends_an_event_as_one_of_the_machines_operations(
        string trigger
    )
    {
        // Discard is declared here, as a host would never serve it: only its field's name keeps it from going out.
        var ir = (JsonObject)Turnstile.Ir.DeepClone();
        ir["triggers"].NotNull().AsArray().Add("Discard");
        var host = new CountingHost();
        var server = new GraphQLMachineServer(
            new GraphQLMachineServerOptions
            {
                Http = new HttpClient(host),
                HandlerFollowsNoRedirects = true,
                Endpoint = new Uri("https://host/trax/graphql"),
                Machine = Turnstile with
                {
                    Ir = ir,
                    Documents =
                    [
                        .. new[] { "start", "get", "discard", "changed", "coin" }.Select(
                            operation => new ClientManifestDocument
                            {
                                Id = $"{operation}-1",
                                Operation = operation,
                                Document =
                                    $"query Q($id: UUID!, $requestId: String!) {{ {operation} }}",
                            }
                        ),
                    ],
                },
                Socket = new NoSocket(),
            }
        );

        var answer = await server
            .EventAsync("i-1", trigger, input: null, "r1", clientResult: null)
            .WaitAsync(Wait, TimeProvider.System);

        answer.Problem.NotNull().Code.Should().Be("NO_TRANSITION");
        host.Requests.Should().Be(0);
    }

    private sealed class CountingHost : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(
                new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"data":{"machines":{"turnstile":{}}}}"""),
                }
            );
        }
    }

    private sealed class NoSocket : Trax.Client.ISubscriptionSocket
    {
        public IDisposable Subscribe(JsonObject payload, Trax.Client.ISubscriptionSink sink) =>
            throw new NotSupportedException();
    }

    // The turnstile's IR with the outcomes and timers given added to it.
    private static JsonObject Declaring(JsonObject outcomes, JsonArray timers)
    {
        var ir = (JsonObject)Turnstile.Ir.DeepClone();
        ir["outcomes"] = outcomes;
        ir["timers"] = timers;
        return ir;
    }

    [Test]
    public async Task Start_settles_once_a_read_that_failed_has_been_read_again()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [TimeSpan.FromMilliseconds(100)]
        );

        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetException(new HttpRequestException("dropped"));
        var again = await server
            .Reads.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);

        start.IsCompleted.Should().BeFalse("the read is still being retried");
        again.SetResult(ServerAnswer.Of(At(1, "Locked")));
        await start.WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Ready);
    }

    [Test]
    public async Task Start_settles_once_a_start_answered_SERVER_OUTDATED_has_been_retried()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: null,
            retryDelays: [TimeSpan.FromMilliseconds(100)]
        );

        var start = controller.StartAsync();
        (
            await server.Starts.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Refused("SERVER_OUTDATED", "Another version answered."));
        var again = await server
            .Starts.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);

        start.IsCompleted.Should().BeFalse("the start is still being retried");
        again.SetResult(ServerAnswer.Of(At(1, "Locked"), "i-1"));
        await start.WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Ready);
    }

    [Test]
    public async Task A_retried_start_whose_answer_stops_the_controller_settles_as_stopped()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: null,
            retryDelays: [],
            predictor: MachinePredictor.FromIr(Turnstile)
        );
        var start = controller.StartAsync();
        (
            await server.Starts.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetException(new HttpRequestException("dropped"));
        await start.WaitAsync(Wait, TimeProvider.System);

        var retry = controller.RetryAsync();
        // A state this client's machine does not have: the answer stops the controller as CLIENT_OUTDATED.
        (
            await server.Starts.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Nowhere"), "i-1"));

        (await retry.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Stopped>()
            .Which.Error.Code.Should()
            .Be("CLIENT_OUTDATED");
        controller.View.Status.Should().Be(MachineStatus.Stopped);
    }

    [Test]
    public async Task Stopping_and_disposing_let_go_of_the_retry_timers()
    {
        var server = new HandServer();
        var controller = Open(server, predictor: null);
        await server.Answer(controller, ServerAnswer.Of(At(1, "Locked")));
        var running = Timers(controller);

        server.Push(new StreamMessage.Refused("FORBIDDEN", "Not yours."));
        // Settled on the controller's scheduler after the push, so the stop has run.
        await controller
            .SendAsync("Coin")
            .WaitAsync(Wait, TimeProvider.System, CancellationToken.None);
        var afterStop = Timers(controller);
        controller.Dispose();
        await controller
            .SendAsync("Coin")
            .WaitAsync(Wait, TimeProvider.System, CancellationToken.None);

        IsDisposed(running).Should().BeTrue("the stop replaced them");
        IsDisposed(afterStop).Should().BeTrue("the controller was disposed");
    }

    [Test]
    public async Task A_lost_stream_stops_the_controller_with_its_code_and_message()
    {
        var server = new HandServer();
        var controller = Open(server, predictor: null);
        await server.Answer(controller, ServerAnswer.Of(At(1, "Locked")));

        server.Push(
            new StreamMessage.Ended(
                StreamEndReason.Lost,
                ClientProblemCodes.StreamLost,
                "The stream was lost: it could not be subscribed again after 5 tries."
            )
        );
        var outcome = await controller
            .SendAsync("Coin")
            .WaitAsync(Wait, TimeProvider.System, CancellationToken.None);

        outcome
            .Should()
            .BeOfType<SendOutcome.Stopped>()
            .Which.Error.Should()
            .Be(
                new MachineError(
                    "STREAM_LOST",
                    "The stream was lost: it could not be subscribed again after 5 tries."
                )
            );
        controller.View.Status.Should().Be(MachineStatus.Stopped);
        controller.Dispose();
    }

    // The source every retry delay waits on, read from the controller's private field.
    private static CancellationTokenSource Timers(ServerMachineController controller) =>
        (CancellationTokenSource)
            typeof(ServerMachineController)
                .GetField("_timers", BindingFlags.NonPublic | BindingFlags.Instance)
                .NotNull()
                .GetValue(controller)
                .NotNull();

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

    [Test]
    public async Task A_send_and_a_sync_before_start_wait_for_it_and_then_go_out()
    {
        var server = new StepServer();
        using var controller = Open(server, id: "i-1", retryDelays: []);
        var coin = controller.SendAsync("Coin", new JsonObject { ["coin"] = "quarter" });
        var sync = controller.SyncToAsync("Unlocked", fields: null, []);

        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Locked")));
        await start.WaitAsync(Wait, TimeProvider.System);
        var sent = await server
            .Events.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        sent.Trigger.Should().Be("Coin");
        sent.Answer.SetResult(
            ServerAnswer.Of(At(2, "Unlocked", new JsonObject { ["paidWith"] = "quarter" }))
        );

        (await coin.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>();
        (await sync.WaitAsync(Wait, TimeProvider.System)).Should().BeOfType<SyncOutcome.Synced>();
    }

    [Test]
    public async Task A_send_after_a_refused_start_fails_NOT_READY()
    {
        var server = new StepServer();
        using var controller = Open(server, id: null, retryDelays: []);
        var start = controller.StartAsync();
        // Sent while the start is in flight, it waits for it, and settles once the start is refused.
        var early = controller.SendAsync("Coin", new JsonObject { ["coin"] = "quarter" });
        (
            await server.Starts.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Refused("FORBIDDEN", "Not yours."));
        await start.WaitAsync(Wait, TimeProvider.System);

        var late = await controller.SendAsync("Push").WaitAsync(Wait, TimeProvider.System);

        late.Should().BeOfType<SendOutcome.Failed>().Which.Problem.Code.Should().Be("NOT_READY");
        (await early.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Failed>()
            .Which.Problem.Code.Should()
            .Be("NOT_READY");
        server.Events.Reader.TryRead(out _).Should().BeFalse();
    }

    [TestCase("FORBIDDEN")]
    [TestCase("TRANSPORT")]
    public async Task A_send_after_a_first_read_that_gave_up_fails_NOT_READY(string answer)
    {
        var server = new StepServer();
        using var controller = Open(server, id: "i-1", retryDelays: []);
        var start = controller.StartAsync();
        var read = await server
            .Reads.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        if (string.Equals(answer, "TRANSPORT", StringComparison.Ordinal))
            read.SetException(new HttpRequestException("dropped"));
        else
            read.SetResult(ServerAnswer.Refused(answer, "No."));
        await start.WaitAsync(Wait, TimeProvider.System);

        var send = await controller.SendAsync("Push").WaitAsync(Wait, TimeProvider.System);

        send.Should().BeOfType<SendOutcome.Failed>().Which.Problem.Code.Should().Be("NOT_READY");
        server.Events.Reader.TryRead(out _).Should().BeFalse();
    }

    [Test]
    public async Task An_answer_whose_numbers_cannot_be_held_fails_the_send_and_the_next_one_goes_out()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [],
            predictor: MachinePredictor.FromIr(Turnstile)
        );
        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Unlocked", new JsonObject { ["paidWith"] = "dollar" })));
        await start.WaitAsync(Wait, TimeProvider.System);

        var push = controller.SendAsync("Push");
        (
            await server.Events.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).Answer.SetResult(
            ServerAnswer.Of(
                At(2, "Locked", (JsonObject)JsonNode.Parse("""{"n":1e400}""").NotNull())
            )
        );

        (await push.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Failed>()
            .Which.Problem.Code.Should()
            .Be("TRANSPORT_ERROR");
        var next = controller.SendAsync("Push");
        var sent = await server
            .Events.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        sent.Trigger.Should().Be("Push");
        sent.Answer.SetResult(ServerAnswer.Of(At(2, "Locked")));
        (await next.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>();
    }

    // The kit holds a minter that throws for an event (request-id-minter-throws); no transcript starts an instance with
    // one, so the start's is held here.
    [Test]
    public async Task A_start_whose_request_id_minter_throws_fails_and_retry_mints_again()
    {
        var server = new StepServer();
        var calls = 0;
        using var controller = new ServerMachineController(
            new ServerMachineOptions
            {
                Machine = Turnstile,
                Server = server,
                RetryDelays = [],
                NewRequestId = () =>
                    ++calls == 1
                        ? throw new InvalidOperationException("the minter threw")
                        : string.Create(CultureInfo.InvariantCulture, $"r{calls}"),
            }
        );

        await controller.StartAsync().WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Loading);
        controller.View.Problem.NotNull().Code.Should().Be("INVALID_REQUEST_ID");
        server.Starts.Reader.TryRead(out _).Should().BeFalse();
        (await controller.SendAsync("Push").WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Failed>()
            .Which.Problem.Code.Should()
            .Be(ClientProblemCodes.NotReady);

        var retry = controller.RetryAsync();
        (
            await server.Starts.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Locked"), "i-1"));

        (await retry.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>();
        controller.View.Id.Should().Be("i-1");
    }

    [Test]
    public async Task A_push_whose_numbers_cannot_be_held_is_dropped_and_the_instance_read_again()
    {
        var server = new HandServer();
        using var controller = Open(server, MachinePredictor.FromIr(Turnstile));
        await server.Answer(controller, ServerAnswer.Of(At(1, "Locked")));

        server.Push(
            new StreamMessage.Changed(
                At(2, "Locked", (JsonObject)JsonNode.Parse("""{"n":1e400}""").NotNull())
            )
        );

        var read = await server
            .Reads.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Ready);
        controller.View.Revision.Should().Be(1);
        read.SetResult(ServerAnswer.Of(At(2, "Locked")));
        var send = controller.SendAsync("Push");
        (
            await server.Events.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).Answer.SetResult(ServerAnswer.Of(At(3, "Locked")));
        (await send.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>();
        controller.View.Error.Should().BeNull();
    }

    [Test]
    public async Task A_first_read_whose_numbers_cannot_be_held_settles_the_start_as_a_failure()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [],
            predictor: MachinePredictor.FromIr(Turnstile)
        );

        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(
            ServerAnswer.Of(
                At(1, "Locked", (JsonObject)JsonNode.Parse("""{"n":-1e400}""").NotNull())
            )
        );

        await start.WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Loading);
        controller.View.Problem.NotNull().Code.Should().Be("TRANSPORT_ERROR");
    }

    [Test]
    public async Task A_first_read_that_gets_through_on_a_retry_shows_no_problem()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [TimeSpan.FromMilliseconds(10)]
        );
        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetException(new HttpRequestException("down"));
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Locked")));

        await start.WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Ready);
        controller.View.Problem.Should().BeNull();
    }

    // The last read either does not get through or is answered by a server another version kept answering.
    [TestCase(false)]
    [TestCase(true)]
    public async Task A_retried_first_read_that_gives_up_after_a_push_opened_the_instance_settles_confirmed(
        bool outdated
    )
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [TimeSpan.FromMilliseconds(50)]
        );
        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetException(new HttpRequestException("down"));
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetException(new HttpRequestException("down"));
        await start.WaitAsync(Wait, TimeProvider.System);
        controller.View.Status.Should().Be(MachineStatus.Loading);

        var retry = controller.RetryAsync();
        var read = await server
            .Reads.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        server.Push(new StreamMessage.Changed(At(1, "Locked")));
        read.SetException(new HttpRequestException("down"));
        var last = await server
            .Reads.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);
        if (outdated)
            last.SetResult(ServerAnswer.Refused("SERVER_OUTDATED", "Another version answered."));
        else
            last.SetException(new HttpRequestException("down"));

        (await retry.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>()
            .Which.Snapshot.Revision.Should()
            .Be(1);
        controller.View.Status.Should().Be(MachineStatus.Ready);
    }

    [Test]
    public async Task A_prediction_that_cannot_be_written_is_sent_without_one_and_the_queue_goes_on()
    {
        var server = new StepServer();
        using var controller = Open(
            server,
            id: "i-1",
            retryDelays: [],
            predictor: new UnwritablePredictions(MachinePredictor.FromIr(Turnstile))
        );
        var start = controller.StartAsync();
        (
            await server.Reads.Reader.ReadAsync().AsTask().WaitAsync(Wait, TimeProvider.System)
        ).SetResult(ServerAnswer.Of(At(1, "Locked")));
        await start.WaitAsync(Wait, TimeProvider.System);

        var coin = controller.SendAsync("Coin", new JsonObject { ["coin"] = "quarter" });
        var sent = await server
            .Events.Reader.ReadAsync()
            .AsTask()
            .WaitAsync(Wait, TimeProvider.System);

        sent.ClientResult.Should().BeNull();
        sent.Answer.SetResult(ServerAnswer.Of(At(2, "Locked")));
        (await coin.WaitAsync(Wait, TimeProvider.System))
            .Should()
            .BeOfType<SendOutcome.Confirmed>();
    }

    // A predictor whose every prediction out of Locked fails to serialize, as one holding a number past a double's range
    // does.
    private sealed class UnwritablePredictions(IMachinePredictor inner) : IMachinePredictor
    {
        public string IrHash => inner.IrHash;

        public AdvanceResult Advance(Snapshot snapshot, string trigger, JsonNode? input) =>
            inner.Advance(snapshot, trigger, input);

        public RehydrationResult Rehydrate(string json) => inner.Rehydrate(json);

        public string Serialize(Snapshot snapshot) =>
            string.Equals(snapshot.State, "Unlocked", StringComparison.Ordinal)
                ? throw new ArgumentException(
                    "NaN and Infinity are not valid canonical JSON numbers.",
                    nameof(snapshot)
                )
                : inner.Serialize(snapshot);

        public bool CanFire(Snapshot snapshot, string trigger, JsonNode? input) =>
            inner.CanFire(snapshot, trigger, input);

        public IReadOnlyList<string> AvailableTriggers(Snapshot snapshot) =>
            inner.AvailableTriggers(snapshot);

        public PlanResult Plan(
            Snapshot snapshot,
            string target,
            PlannedEvent? fields,
            IReadOnlyList<string> navigation,
            int? maxDepth = null
        ) => inner.Plan(snapshot, target, fields, navigation, maxDepth);
    }

    // A server whose every start, event and read the test answers by hand, as each arrives.
    private sealed class StepServer : IMachineServer
    {
        public Channel<TaskCompletionSource<ServerAnswer>> Starts { get; } =
            Channel.CreateUnbounded<TaskCompletionSource<ServerAnswer>>();

        public Channel<TaskCompletionSource<ServerAnswer>> Reads { get; } =
            Channel.CreateUnbounded<TaskCompletionSource<ServerAnswer>>();

        public Channel<HandServer.Sent> Events { get; } =
            Channel.CreateUnbounded<HandServer.Sent>();

        private static Task<ServerAnswer> Hand(Channel<TaskCompletionSource<ServerAnswer>> to)
        {
            var answer = new TaskCompletionSource<ServerAnswer>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            to.Writer.TryWrite(answer);
            return answer.Task;
        }

        public Task<ServerAnswer> StartAsync(
            JsonNode? input,
            string requestId,
            CancellationToken cancellationToken = default
        ) => Hand(Starts);

        public Task<ServerAnswer> EventAsync(
            string id,
            string trigger,
            JsonNode? input,
            string requestId,
            string? clientResult,
            CancellationToken cancellationToken = default
        )
        {
            var sent = new HandServer.Sent(trigger, input, clientResult);
            Events.Writer.TryWrite(sent);
            return sent.Answer.Task;
        }

        public Task<ServerAnswer> GetAsync(
            string id,
            CancellationToken cancellationToken = default
        ) => Hand(Reads);

        private Action<StreamMessage>? _onMessage;

        public IDisposable Subscribe(string id, Action<StreamMessage> onMessage)
        {
            _onMessage = onMessage;
            return new Nothing();
        }

        // Delivers a message on the instance's stream, as a push from the server would arrive.
        public void Push(StreamMessage message) =>
            (_onMessage ?? throw new InvalidOperationException("Nothing subscribed."))(message);

        private sealed class Nothing : IDisposable
        {
            public void Dispose() { }
        }
    }

    // The kit holds that the start settles (dispose-with-a-read-in-flight); here, that the read itself is let go.
    [Test]
    public async Task Disposing_with_the_first_read_in_flight_cancels_it_and_settles_the_start()
    {
        var server = new ReadsUntilCancelled();
        var controller = new ServerMachineController(
            new ServerMachineOptions
            {
                Machine = Turnstile,
                Server = server,
                Id = "i-1",
            }
        );
        var start = controller.StartAsync();
        var token = await server.Read.Task.WaitAsync(Wait, TimeProvider.System);

        controller.Dispose();

        await start.WaitAsync(Wait, TimeProvider.System, CancellationToken.None);
        token.IsCancellationRequested.Should().BeTrue();
    }

    // A server whose reads wait until the caller lets them go.
    private sealed class ReadsUntilCancelled : IMachineServer
    {
        public TaskCompletionSource<CancellationToken> Read { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ServerAnswer> StartAsync(
            JsonNode? input,
            string requestId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<ServerAnswer> EventAsync(
            string id,
            string trigger,
            JsonNode? input,
            string requestId,
            string? clientResult,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public async Task<ServerAnswer> GetAsync(
            string id,
            CancellationToken cancellationToken = default
        )
        {
            Read.TrySetResult(cancellationToken);
            // allowed-delay: ends only when the controller cancels the read, which is what the test waits for.
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("Unreachable.");
        }

        public IDisposable Subscribe(string id, Action<StreamMessage> onMessage) => new Closer();

        private sealed class Closer : IDisposable
        {
            public void Dispose() { }
        }
    }

    [Test]
    public async Task A_subscribe_that_throws_stops_the_controller_with_a_transport_error()
    {
        using var controller = new ServerMachineController(
            new ServerMachineOptions
            {
                Machine = Turnstile,
                Server = new SubscribeThrows(),
                Id = "i-1",
            }
        );

        await controller.StartAsync().WaitAsync(Wait, TimeProvider.System);
        var outcome = await controller.SendAsync("Push").WaitAsync(Wait, TimeProvider.System);

        outcome
            .Should()
            .BeOfType<SendOutcome.Stopped>()
            .Which.Error.Code.Should()
            .Be(ClientProblemCodes.TransportError);
        controller.View.Status.Should().Be(MachineStatus.Stopped);
        controller.View.Error.NotNull().Code.Should().Be(ClientProblemCodes.TransportError);
    }

    // A server whose every read answers the turnstile locked, and whose Subscribe throws, as a custom server's bug would.
    private sealed class SubscribeThrows : IMachineServer
    {
        public Task<ServerAnswer> StartAsync(
            JsonNode? input,
            string requestId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<ServerAnswer> EventAsync(
            string id,
            string trigger,
            JsonNode? input,
            string requestId,
            string? clientResult,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<ServerAnswer> GetAsync(
            string id,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(ServerAnswer.Of(At(1, "Locked")));

        public IDisposable Subscribe(string id, Action<StreamMessage> onMessage) =>
            throw new InvalidOperationException("a custom server's bug");
    }

    private static ServerMachineController Open(
        StepServer server,
        string? id,
        IReadOnlyList<TimeSpan> retryDelays,
        IMachinePredictor? predictor = null
    ) =>
        new(
            new ServerMachineOptions
            {
                Machine = Turnstile,
                Server = server,
                Predictor = predictor,
                Id = id,
                RetryDelays = retryDelays,
            }
        );

    private static ServerMachineController Open(HandServer server, IMachinePredictor? predictor) =>
        new(
            new ServerMachineOptions
            {
                Machine = Turnstile,
                Server = server,
                Predictor = predictor,
                Id = "i-1",
            }
        );
}

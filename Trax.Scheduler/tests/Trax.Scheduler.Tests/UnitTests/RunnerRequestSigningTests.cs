using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Core.Extensions;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Http;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.RequestSigning;
using Trax.Scheduler.Services.RunExecutor;

namespace Trax.Scheduler.Tests.UnitTests;

/// <summary>
/// The runner request signature and the verifier's posture, freshness and replay checks, plus the
/// HTTP senders that attach the signature. Enforces <c>docs/adr/0006-a-runner-requires-an-authorization-posture.md</c>.
/// </summary>
[Property("adr", "docs/adr/0006-a-runner-requires-an-authorization-posture.md")]
[TestFixture]
public class RunnerRequestSigningTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"metadataId":1}""");

    private static RunnerRequestVerifier Verifier(
        Action<TraxJobRunnerOptions>? configure = null,
        TimeProvider? time = null
    )
    {
        var options = new TraxJobRunnerOptions { SigningKey = Key };
        configure?.Invoke(options);
        return new RunnerRequestVerifier(
            options,
            NullLogger<RunnerRequestVerifier>.Instance,
            new InMemoryNonceStore(),
            time
        );
    }

    private static string Sign(
        RunnerRequestPurpose purpose = RunnerRequestPurpose.Execute,
        byte[]? body = null
    ) => RunnerRequestSignature.Create(Key, purpose, body ?? Body, TimeProvider.System);

    #region Verification

    private static readonly byte[] PreviousKey = Enumerable
        .Range(50, 32)
        .Select(i => (byte)i)
        .ToArray();

    [Test]
    public async Task Verify_SignedWithAPreviousKey_IsAccepted()
    {
        var verifier = Verifier(o => o.PreviousSigningKeys = [PreviousKey], TimeProvider.System);
        var signature = RunnerRequestSignature.Create(
            PreviousKey,
            RunnerRequestPurpose.Execute,
            Body,
            TimeProvider.System
        );

        (
            await verifier.VerifyAsync(
                RunnerRequestPurpose.Execute,
                Body,
                signature,
                requireFresh: true
            )
        )
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
    }

    [Test]
    public async Task Verify_SignedWithAKeyNeitherCurrentNorPrevious_IsInvalid()
    {
        var verifier = Verifier(o => o.PreviousSigningKeys = [PreviousKey], TimeProvider.System);
        var unknown = Enumerable.Range(90, 32).Select(i => (byte)i).ToArray();
        var signature = RunnerRequestSignature.Create(
            unknown,
            RunnerRequestPurpose.Execute,
            Body,
            TimeProvider.System
        );

        (
            await verifier.VerifyAsync(
                RunnerRequestPurpose.Execute,
                Body,
                signature,
                requireFresh: true
            )
        )
            .Should()
            .Be(RunnerRequestVerdict.Invalid);
    }

    [Test]
    public void SignResponse_WithAPreviousKeyConfigured_SignsWithTheCurrentKey()
    {
        var verifier = Verifier(o => o.PreviousSigningKeys = [PreviousKey], TimeProvider.System);
        var request = RunnerRequestSignature.Create(
            PreviousKey,
            RunnerRequestPurpose.Run,
            Body,
            TimeProvider.System
        );

        var response = verifier.SignResponse(RunnerRequestPurpose.Run, request, Body);

        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Run, request, response, Body)
            .Should()
            .BeTrue();
        RunnerRequestSignature
            .VerifyResponse(PreviousKey, RunnerRequestPurpose.Run, request, response, Body)
            .Should()
            .BeFalse();
        RunnerRequestSignature
            .VerifyResponse([PreviousKey, Key], RunnerRequestPurpose.Run, request, response, Body)
            .Should()
            .BeTrue("a scheduler that keeps the new key as a previous one still reads the answer");
    }

    [Test]
    public void Options_APreviousKeyShorterThan32Bytes_IsRefused() =>
        FluentActions
            .Invoking(() =>
                Verifier(o => o.PreviousSigningKeys = [new byte[16]], TimeProvider.System)
            )
            .Should()
            .Throw<ArgumentException>()
            .WithMessage("*at least 32 bytes*");

    [Test]
    public void Options_PreviousKeysWithoutACurrentKey_AreRefused() =>
        FluentActions
            .Invoking(() =>
                Verifier(
                    o =>
                    {
                        o.SigningKey = null;
                        o.AllowUnsignedRequests();
                        o.PreviousSigningKeys = [PreviousKey];
                    },
                    TimeProvider.System
                )
            )
            .Should()
            .Throw<ArgumentException>()
            .WithMessage("*SigningKey*");

    [Test]
    public async Task Verify_ValidSignature_IsAccepted() =>
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Execute, Body, Sign(), requireFresh: true)
        )
            .Should()
            .Be(RunnerRequestVerdict.Accepted);

    [Test]
    public async Task Verify_NoSignature_IsMissing() =>
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(
                    RunnerRequestPurpose.Execute,
                    Body,
                    signature: null,
                    requireFresh: true
                )
        )
            .Should()
            .Be(RunnerRequestVerdict.Missing);

    [Test]
    public async Task Verify_BodyChangedAfterSigning_IsInvalid() =>
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(
                    RunnerRequestPurpose.Execute,
                    Encoding.UTF8.GetBytes("""{"metadataId":2}"""),
                    Sign(),
                    requireFresh: true
                )
        )
            .Should()
            .Be(RunnerRequestVerdict.Invalid);

    [Test]
    public async Task Verify_SignedForTheOtherPurpose_IsInvalid() =>
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(
                    RunnerRequestPurpose.Run,
                    Body,
                    Sign(RunnerRequestPurpose.Execute),
                    requireFresh: true
                )
        )
            .Should()
            .Be(RunnerRequestVerdict.Invalid);

    [TestCase("")]
    [TestCase("garbage")]
    [TestCase("v2,t=1,n=00000000000000000000000000000000,s=AAAA")]
    [TestCase("v1,t=abc,n=00000000000000000000000000000000,s=AAAA")]
    [TestCase("v1,t=1,n=short,s=AAAA")]
    [TestCase("v1,t=1,n=00000000000000000000000000000000,s=not base64!")]
    public async Task Verify_MalformedSignature_IsRefused(string signature) =>
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Execute, Body, signature, requireFresh: true)
        )
            .Should()
            .BeOneOf(RunnerRequestVerdict.Missing, RunnerRequestVerdict.Invalid);

    [Test]
    public async Task Verify_TimestampOutsideTheSkew_IsStale()
    {
        var old = TimeProvider.System.GetUtcNow().AddMinutes(-10).ToUnixTimeSeconds();
        var signature = RunnerRequestSignature.Create(
            Key,
            RunnerRequestPurpose.Run,
            Body,
            old,
            Convert.ToHexString(Guid.NewGuid().ToByteArray())
        );

        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Run, Body, signature, requireFresh: true)
        )
            .Should()
            .Be(RunnerRequestVerdict.Stale);
    }

    [Test]
    public async Task Verify_TimestampOutsideTheSkew_WhenFreshnessIsNotRequired_IsAccepted()
    {
        var old = TimeProvider.System.GetUtcNow().AddHours(-3).ToUnixTimeSeconds();
        var signature = RunnerRequestSignature.Create(
            Key,
            RunnerRequestPurpose.Execute,
            Body,
            old,
            Convert.ToHexString(Guid.NewGuid().ToByteArray())
        );

        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Execute, Body, signature, requireFresh: false)
        )
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
    }

    [Test]
    public async Task Verify_SameSignatureTwice_IsReplayed()
    {
        var verifier = Verifier(time: TimeProvider.System);
        var signature = Sign(RunnerRequestPurpose.Run);

        (await verifier.VerifyAsync(RunnerRequestPurpose.Run, Body, signature, requireFresh: true))
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
        (await verifier.VerifyAsync(RunnerRequestPurpose.Run, Body, signature, requireFresh: true))
            .Should()
            .Be(
                RunnerRequestVerdict.Replayed,
                "a synchronous request's nonce is accepted once (see docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            );
    }

    [Test]
    public async Task Verify_ForgedSignature_DoesNotConsumeTheNonce()
    {
        // The nonce is remembered only after the MAC verifies, so a caller without the key
        // cannot spend a nonce the scheduler is about to use.
        var verifier = Verifier(time: TimeProvider.System);
        var genuine = Sign(RunnerRequestPurpose.Run);
        var forged =
            genuine[..genuine.LastIndexOf("s=", StringComparison.Ordinal)]
            + "s="
            + Convert.ToBase64String(new byte[32]);

        (await verifier.VerifyAsync(RunnerRequestPurpose.Run, Body, forged, requireFresh: true))
            .Should()
            .Be(RunnerRequestVerdict.Invalid);
        (await verifier.VerifyAsync(RunnerRequestPurpose.Run, Body, genuine, requireFresh: true))
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
    }

    [Test]
    public async Task Verify_NoSigningKey_AcceptsWithoutASignature() => (
            await Verifier(
                    o =>
                    {
                        o.SigningKey = null;
                        o.AllowUnsignedRequests();
                    },
                    TimeProvider.System
                )
                .VerifyAsync(RunnerRequestPurpose.Run, Body, signature: null, requireFresh: true)
        ).Should().Be(RunnerRequestVerdict.Accepted);

    #endregion

    #region Posture

    [Test]
    public void EnsurePosture_NothingConfigured_Throws()
    {
        var verifier = Verifier(o => o.SigningKey = null, TimeProvider.System);

        var act = () => verifier.EnsurePosture("test-entry");

        act.Should()
            .Throw<InvalidOperationException>(
                "an entry point with no posture refuses to start (see docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            )
            .WithMessage("*no authorization posture*");
    }

    [Test]
    public void EnsurePosture_PolicyOnly_ThrowsWhereAPolicyCannotApply()
    {
        var verifier = Verifier(
            o =>
            {
                o.SigningKey = null;
                o.AuthorizationPolicy = "scheduler";
            },
            TimeProvider.System
        );

        var act = () => verifier.EnsurePosture("sqs");

        act.Should().Throw<InvalidOperationException>();
        verifier
            .Invoking(v => v.EnsurePosture("/trax/run", policyApplies: true))
            .Should()
            .NotThrow();
    }

    [Test]
    public void EnsurePosture_SigningKeyOrUnsignedOptIn_Passes()
    {
        Verifier(time: TimeProvider.System).Invoking(v => v.EnsurePosture("a")).Should().NotThrow();
        Verifier(
                o =>
                {
                    o.SigningKey = null;
                    o.AllowUnsignedRequests();
                },
                TimeProvider.System
            )
            .Invoking(v => v.EnsurePosture("b"))
            .Should()
            .NotThrow();
    }

    [Test]
    public void EnsurePosture_UnsignedOptIn_LogsAWarningOncePerEntryPoint()
    {
        var logger = new CapturingLogger();
        var verifier = new RunnerRequestVerifier(
            new TraxJobRunnerOptions().AllowUnsignedRequests(),
            logger
        );

        verifier.EnsurePosture("/trax/run");
        verifier.EnsurePosture("/trax/run");
        verifier.EnsurePosture("/trax/execute");

        logger.Warnings.Should().HaveCount(2);
        logger.Warnings.Should().AllSatisfy(w => w.Should().Contain("AllowUnsignedRequests"));
    }

    private sealed class CapturingLogger
        : Microsoft.Extensions.Logging.ILogger<RunnerRequestVerifier>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }

    [Test]
    public void Options_ShortKey_Throws()
    {
        var act = () =>
            new RunnerRequestVerifier(
                new TraxJobRunnerOptions { SigningKey = new byte[16] },
                NullLogger<RunnerRequestVerifier>.Instance
            );

        act.Should().Throw<ArgumentException>().WithMessage("*at least 32 bytes*");
    }

    #endregion

    #region HTTP senders

    [Test]
    public async Task HttpJobSubmitter_WithSigningKey_SignsTheExactBodySent()
    {
        var handler = new CapturingHandler(HttpStatusCode.OK, """{"metadataId":7}""");
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var submitter = new HttpJobSubmitter(
            client,
            new RemoteWorkerOptions { BaseUrl = "http://test/", SigningKey = Key },
            NullLogger<HttpJobSubmitter>.Instance,
            TimeProvider.System
        );

        await submitter.EnqueueAsync(7);

        var (body, signature) = handler.Requests.Single();
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Execute, body, signature, requireFresh: true)
        )
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
        JsonSerializer
            .Deserialize<RemoteJobRequest>(
                body,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    RespectNullableAnnotations = false,
                    RespectRequiredConstructorParameters = false,
                }
            )
            .NotNull()
            .MetadataId.Should()
            .Be(7);
    }

    [Test]
    public async Task HttpJobSubmitter_WithoutSigningKey_SendsNoSignature()
    {
        var handler = new CapturingHandler(HttpStatusCode.OK, """{"metadataId":7}""");
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var submitter = new HttpJobSubmitter(
            client,
            new RemoteWorkerOptions { BaseUrl = "http://test/" },
            NullLogger<HttpJobSubmitter>.Instance,
            TimeProvider.System
        );

        await submitter.EnqueueAsync(7);

        handler.Requests.Single().Signature.Should().BeNull();
    }

    // How a runner with the key answers: signed over the exact body, bound to the request.
    private static string? RunnerSigns(string? requestSignature, byte[] responseBody) =>
        RunnerRequestSignature.CreateResponse(
            Key,
            RunnerRequestPurpose.Run,
            requestSignature,
            responseBody
        );

    private static HttpRunExecutor SigningRunExecutor(
        HttpMessageHandler handler,
        int retries = 0
    ) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("http://test/") },
            new RemoteRunOptions
            {
                BaseUrl = "http://test/",
                SigningKey = Key,
                Retry = new HttpRetryOptions
                {
                    MaxRetries = retries,
                    BaseDelay = TimeSpan.FromMilliseconds(1),
                    MaxDelay = TimeSpan.FromMilliseconds(1),
                },
            },
            NullLogger<HttpRunExecutor>.Instance,
            TimeProvider.System
        );

    private static Task<Trax.Mediator.Services.TrainExecution.RunTrainResult> RunThrough(
        HttpRunExecutor executor
    ) => executor.ExecuteAsync("My.Train", new { Name = "x" }, typeof(Trax.Core.Functional.Unit));

    private static readonly string RunAnswer = JsonSerializer.Serialize(
        new RemoteRunResponse(MetadataId: 1)
    );

    [Test]
    public async Task HttpRunExecutor_WithSigningKey_SignsForRun()
    {
        var handler = new CapturingHandler(
            HttpStatusCode.OK,
            RunAnswer,
            responseSignature: RunnerSigns
        );

        await RunThrough(SigningRunExecutor(handler));

        var (body, signature) = handler.Requests.Single();
        (
            await Verifier(time: TimeProvider.System)
                .VerifyAsync(RunnerRequestPurpose.Run, body, signature, requireFresh: true)
        )
            .Should()
            .Be(RunnerRequestVerdict.Accepted);
    }

    [Test]
    public async Task HttpRunExecutor_WithSigningKey_AnUnsignedResponse_IsAFailure()
    {
        var handler = new CapturingHandler(HttpStatusCode.OK, RunAnswer);

        var act = () => RunThrough(SigningRunExecutor(handler));

        await act.Should()
            .ThrowAsync<RemoteRunException>(
                "with a signing key only an answer the runner signed is read (see "
                    + "docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            )
            .WithMessage(
                $"*not signed for this request*{RunnerRequestSignature.ResponseHeaderName}*"
            );
    }

    [Test]
    public async Task HttpRunExecutor_WithSigningKey_AResponseSignedForAnotherRequest_IsAFailure()
    {
        var other = Sign(RunnerRequestPurpose.Run);
        var handler = new CapturingHandler(
            HttpStatusCode.OK,
            RunAnswer,
            responseSignature: (_, body) => RunnerSigns(other, body)
        );

        var act = () => RunThrough(SigningRunExecutor(handler));

        await act.Should()
            .ThrowAsync<RemoteRunException>(
                "the response signature is bound to the nonce of the request it answers (see "
                    + "docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            )
            .WithMessage("*signature does not match*");
    }

    [Test]
    public async Task HttpRunExecutor_WithSigningKey_AResponseWhoseBodyIsNotTheSignedOne_IsAFailure()
    {
        var signedFor = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new RemoteRunResponse(MetadataId: 2))
        );
        var handler = new CapturingHandler(
            HttpStatusCode.OK,
            RunAnswer,
            responseSignature: (request, _) => RunnerSigns(request, signedFor)
        );

        var act = () => RunThrough(SigningRunExecutor(handler));

        await act.Should()
            .ThrowAsync<RemoteRunException>(
                "the response signature covers the exact body (see "
                    + "docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            )
            .WithMessage("*signature does not match*");
    }

    [Test]
    public async Task HttpRunExecutor_WithSigningKey_AfterARetry_ReadsTheAnswerToTheLastAttempt()
    {
        var handler = new CapturingHandler(
            HttpStatusCode.ServiceUnavailable,
            RunAnswer,
            okAfter: 1,
            responseSignature: RunnerSigns
        );

        var result = await RunThrough(SigningRunExecutor(handler, retries: 2));

        handler.Requests.Should().HaveCount(2);
        result
            .MetadataId.Should()
            .Be(
                1,
                "the answer is checked against the attempt it answers, not the first one (see "
                    + "docs/adr/0006-a-runner-requires-an-authorization-posture.md)"
            );
    }

    [Test]
    public void ResponseSignature_IsNotARequestSignature()
    {
        var request = Sign(RunnerRequestPurpose.Run);
        var response = RunnerRequestSignature.CreateResponse(
            Key,
            RunnerRequestPurpose.Run,
            request,
            Body
        );

        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Run, request, response, Body)
            .Should()
            .BeTrue();
        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Execute, request, response, Body)
            .Should()
            .BeFalse("the purpose is part of the signed text");
        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Run, request, request, Body)
            .Should()
            .BeFalse("a request signature is not a response signature");
    }

    [TestCase(61)]
    [TestCase(int.MaxValue)]
    public void AddTraxJobRunner_AClockSkewOverAnHour_IsRefused(int minutes)
    {
        var skew = minutes == int.MaxValue ? TimeSpan.MaxValue : TimeSpan.FromMinutes(minutes);

        var act = () =>
            new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddTraxJobRunner(o =>
            {
                o.SigningKey = Key;
                o.MaxClockSkew = skew;
            });

        act.Should()
            .Throw<ArgumentOutOfRangeException>()
            .WithMessage("*MaxClockSkew must be at most one hour*");
    }

    [Test]
    public void AddTraxJobRunner_AClockSkewOfAnHour_IsAccepted()
    {
        var act = () =>
            new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddTraxJobRunner(o =>
            {
                o.SigningKey = Key;
                o.MaxClockSkew = TimeSpan.FromHours(1);
            });

        act.Should().NotThrow();
    }

    [Test]
    public void RequestAndResponseMacs_AreDomainSeparated_EvenInEachOthersHeaderFormat()
    {
        const long timestamp = 1_700_000_000;
        const string nonce = "0123456789ABCDEF0123456789ABCDEF";
        var request = RunnerRequestSignature.Create(
            Key,
            RunnerRequestPurpose.Run,
            Body,
            timestamp,
            nonce
        );
        var response = RunnerRequestSignature
            .CreateResponse(Key, RunnerRequestPurpose.Run, request, Body)
            .NotNull();
        var requestMac = request[(request.IndexOf(",s=", StringComparison.Ordinal) + 3)..];
        var responseMac = response[(response.IndexOf(",s=", StringComparison.Ordinal) + 3)..];

        // Over the same key, nonce and body, each MAC moved into the other's header format.
        var requestMacAsAResponse = $"v1,s={requestMac}";
        var responseMacAsARequest = $"v1,t={timestamp},n={nonce},s={responseMac}";

        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Run, request, response, Body)
            .Should()
            .BeTrue("the response's own MAC verifies");
        RunnerRequestSignature
            .VerifyResponse(Key, RunnerRequestPurpose.Run, request, requestMacAsAResponse, Body)
            .Should()
            .BeFalse("a request MAC is computed under another prefix than a response MAC");
        RunnerRequestSignature
            .TryVerifyMac(Key, RunnerRequestPurpose.Run, Body, request, out _, out _)
            .Should()
            .BeTrue("the request's own MAC verifies");
        RunnerRequestSignature
            .TryVerifyMac(Key, RunnerRequestPurpose.Run, Body, responseMacAsARequest, out _, out _)
            .Should()
            .BeFalse("a response MAC is computed under another prefix than a request MAC");
    }

    [Test]
    public async Task PostWithRetry_EachAttemptCarriesItsOwnNonce()
    {
        var handler = new CapturingHandler(HttpStatusCode.ServiceUnavailable, "", okAfter: 1);
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };

        using var response = await HttpRetryHelper.PostWithRetryAsync(
            client,
            new RemoteJobRequest(1),
            new HttpRetryOptions
            {
                MaxRetries = 2,
                BaseDelay = TimeSpan.FromMilliseconds(1),
                MaxDelay = TimeSpan.FromMilliseconds(1),
            },
            logger: null,
            TimeProvider.System,
            CancellationToken.None,
            Key,
            RunnerRequestPurpose.Execute
        );

        handler.Requests.Should().HaveCount(2);
        var verifier = Verifier(time: TimeProvider.System);
        foreach (var (body, signature) in handler.Requests)
            (
                await verifier.VerifyAsync(
                    RunnerRequestPurpose.Execute,
                    body,
                    signature,
                    requireFresh: true
                )
            )
                .Should()
                .Be(RunnerRequestVerdict.Accepted);
    }

    /// <summary>
    /// Records each request and answers it. <paramref name="responseSignature"/>, given the
    /// request's signature and the response body, returns the response signature header to send,
    /// or null for none.
    /// </summary>
    private sealed class CapturingHandler(
        HttpStatusCode status,
        string responseBody,
        int okAfter = 0,
        Func<string?, byte[], string?>? responseSignature = null
    ) : HttpMessageHandler
    {
        public List<(byte[] Body, string? Signature)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var body = await request
                .Content.NotNull()
                .ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            var signature = request.Headers.TryGetValues(
                RunnerRequestSignature.HeaderName,
                out var values
            )
                ? values.Single()
                : null;
            Requests.Add((body, signature));

            var code = okAfter > 0 && Requests.Count > okAfter ? HttpStatusCode.OK : status;
            var response = new HttpResponseMessage(code)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
            if (
                responseSignature?.Invoke(signature, Encoding.UTF8.GetBytes(responseBody)) is
                { } header
            )
                response.Headers.TryAddWithoutValidation(
                    RunnerRequestSignature.ResponseHeaderName,
                    header
                );
            return response;
        }
    }

    #endregion
}

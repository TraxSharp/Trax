using System.CommandLine;
using System.Text;
using Trax.Cli.Machines;
using Trax.Cli.Machines.Decisions;
using Trax.Core.Decisions;
using Trax.Effect.Decisions.SystemOne;

namespace Trax.Cli.Commands;

/// <summary>
/// <c>trax machine eval</c>: asks a live decider every decision the features show an answer for, reports how often its
/// answer routes where the features say, and records the answers beside the features; with <c>--check</c>, asks
/// nothing and fails when the recorded answers are stale or under a decision's <c>Eval: at least</c> floor.
/// </summary>
/// <remarks>
/// The decider and its endpoint come from the command line only, never from the lexicon or the host file, so a change
/// to the features cannot redirect where their text is sent. An endpoint that is not loopback needs
/// <c>--allow-remote</c>. <c>--decider</c> asks a decider from an assembly instead, such as a rule table standing in
/// for a model, in this process.
/// </remarks>
internal static class MachineEvalCommand
{
    /// <summary>The environment variable the decider's API key is read from unless <c>--api-key-env</c> names another.</summary>
    internal const string DefaultApiKeyEnv = "TRAX_DECIDER_API_KEY";

    /// <summary>What <c>trax machine eval</c> was asked to do.</summary>
    internal sealed record Arguments(
        string FeaturesDir,
        string? GlossaryPath,
        IReadOnlyList<string> Trains,
        bool Check,
        string? Endpoint,
        string? Model,
        string ApiKeyEnv = DefaultApiKeyEnv,
        bool AllowRemote = false,
        string? DeciderAssembly = null,
        string? DeciderType = null
    );

    internal static Command Create()
    {
        var options = new EvalOptions();
        var command = new Command(
            "eval",
            "Ask a live decider every decision the features show an answer for, report how often it routes as they say, and record its answers beside them as <name>.answers."
        )
        {
            options.Features,
            options.Glossary,
            options.Trains,
            options.Check,
            options.Endpoint,
            options.Model,
            options.ApiKeyEnv,
            options.AllowRemote,
            options.Decider,
            options.DeciderType,
        };
        command.SetAction(
            (parseResult, cancellationToken) =>
                RunAsync(
                    options.Arguments(parseResult),
                    parseResult.InvocationConfiguration.Output,
                    parseResult.InvocationConfiguration.Error,
                    connect: null,
                    cancellationToken
                )
        );
        return command;
    }

    // The options of 'trax machine eval', and the arguments they give.
    private sealed class EvalOptions
    {
        public Option<DirectoryInfo> Features { get; } =
            new("--features")
            {
                Description = "Directory of .feature files, read recursively, with their lexicon.",
                Required = true,
            };
        public Option<FileInfo?> Glossary { get; } =
            new("--glossary")
            {
                Description =
                    "A glossary's JSON file, for features not yet written with a lexicon. Without it, the features directory's lexicon is read.",
            };
        public Option<FileInfo[]> Trains { get; } =
            new("--trains")
            {
                Description =
                    "A train assembly (.dll) the lexicon reads each train's input and output records from. Repeat for several.",
                AllowMultipleArgumentsPerToken = false,
            };
        public Option<bool> Check { get; } =
            new("--check")
            {
                Description =
                    "Ask nothing and write nothing: exit 1 if a recorded answer is stale (the question, decider, text or model changed, or a scenario was added or is gone) or a decision's recorded accuracy is under its Eval: at least floor.",
            };
        public Option<string?> Endpoint { get; } =
            new("--endpoint")
            {
                Description =
                    "The System One decider's URL. Never read from the lexicon or the host file. One that is not loopback needs --allow-remote.",
            };
        public Option<string?> Model { get; } =
            new("--model")
            {
                Description =
                    "The model to ask, pinned to a version. With --check, the model every recorded answer must come from.",
            };
        public Option<string> ApiKeyEnv { get; } =
            new("--api-key-env")
            {
                Description =
                    $"The environment variable holding the decider's API key. Defaults to {DefaultApiKeyEnv}; unset sends none.",
                DefaultValueFactory = _ => DefaultApiKeyEnv,
            };
        public Option<bool> AllowRemote { get; } =
            new("--allow-remote")
            {
                Description =
                    "Send the features' text to an endpoint that is not on this machine. Without it, only a loopback endpoint is asked.",
            };

        public Option<FileInfo?> Decider { get; } =
            new("--decider")
            {
                Description =
                    "An assembly (.dll) holding the decider to ask in place of System One: a public IDecider with a public parameterless constructor, such as a rule table. Its code runs in this process; name only an assembly you built.",
            };
        public Option<string?> DeciderType { get; } =
            new("--decider-type")
            {
                Description =
                    "The full name of the decider to ask, when the --decider assembly holds several.",
            };

        public Arguments Arguments(ParseResult parseResult) =>
            new(
                parseResult.GetRequiredValue(Features).FullName,
                parseResult.GetValue(Glossary)?.FullName,
                (parseResult.GetValue(Trains) ?? []).Select(f => f.FullName).ToList(),
                parseResult.GetValue(Check),
                parseResult.GetValue(Endpoint),
                parseResult.GetValue(Model),
                parseResult.GetValue(ApiKeyEnv) ?? DefaultApiKeyEnv,
                parseResult.GetValue(AllowRemote),
                parseResult.GetValue(Decider)?.FullName,
                parseResult.GetValue(DeciderType)
            );
    }

    /// <summary>Runs <c>trax machine eval</c>.</summary>
    /// <param name="connect">
    /// Makes the decider from its options once the endpoint is allowed; null for a <see cref="SystemOneDecider"/>.
    /// Tests give a scripted one here, so nothing reaches the network.
    /// </param>
    internal static async Task<int> RunAsync(
        Arguments args,
        TextWriter stdout,
        TextWriter stderr,
        Func<SystemOneOptions, IDecider>? connect = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var read = await FeatureDirectory
                .ReadFeaturesAsync(args.FeaturesDir, args.GlossaryPath, args.Trains)
                .ConfigureAwait(false);
            var glossary = read.Glossary.Inner;
            var (examples, problems) = await DecisionExamples
                .ReadAsync(glossary, read.Features)
                .ConfigureAwait(false);
            if (problems.Count > 0)
            {
                foreach (var problem in problems)
                    await stderr.WriteLineAsync(problem).ConfigureAwait(false);
                return 1;
            }

            if (args.Check)
                return await CheckAsync(args, examples, glossary.Decisions.Values, stdout, stderr)
                    .ConfigureAwait(false);

            if (examples.Count == 0)
            {
                await stdout
                    .WriteLineAsync(
                        "No scenario names an outcome of a decision, so there is nothing to ask."
                    )
                    .ConfigureAwait(false);
                return 0;
            }
            return await AskAsync(
                    args,
                    examples,
                    glossary.Decisions.Values,
                    connect,
                    stdout,
                    stderr,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (FeatureMachinesException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
        catch (IOException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
        catch (UnauthorizedAccessException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    // Asks the decider every case, reports, and records the answers. Nothing is recorded when the decider fails.
    private static async Task<int> AskAsync(
        Arguments args,
        IReadOnlyList<DecisionExample> examples,
        IEnumerable<Trax.StateMachine.Features.DeclaredDecision> decisions,
        Func<SystemOneOptions, IDecider>? connect,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        if (await DeciderAsync(args, connect, stderr).ConfigureAwait(false) is not { } made)
            return 1;
        var (decider, model) = made;
        List<AnswerEntry> entries;
        try
        {
            entries = await DecisionEval
                .AskAsync(examples, decider, model, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            await stderr
                .WriteLineAsync($"The decider failed, so nothing was recorded: {ex.Message}")
                .ConfigureAwait(false);
            return 1;
        }
        finally
        {
            (decider as IDisposable)?.Dispose();
        }
        return await RecordAsync(args.FeaturesDir, examples, entries, decisions, stdout)
            .ConfigureAwait(false);
    }

    private static async Task<int> RecordAsync(
        string featuresDir,
        IReadOnlyList<DecisionExample> examples,
        List<AnswerEntry> entries,
        IEnumerable<Trax.StateMachine.Features.DeclaredDecision> decisions,
        TextWriter stdout
    )
    {
        var below = await DecisionEval
            .ReportAsync(examples.Zip(entries).ToList(), decisions, stdout)
            .ConfigureAwait(false);
        foreach (var line in await WriteAsync(featuresDir, entries).ConfigureAwait(false))
            await stdout.WriteLineAsync(line).ConfigureAwait(false);
        if (below.Count > 0)
            await stdout
                .WriteLineAsync(
                    $"{below.Count} decision(s) under their Eval: at least floor: `trax machine eval --check` will fail until they are not."
                )
                .ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// What is wrong with the answers recorded under the features directory, for <c>from-gherkin --check</c>: every
    /// stale answer, and every decision under its floor. Empty when none is recorded, or every one stands.
    /// </summary>
    /// <exception cref="FeatureMachinesException">A path is wrong, or an answers file is not one.</exception>
    internal static async Task<List<string>> StaleAnswersAsync(
        string featuresDir,
        string? glossaryPath,
        IReadOnlyList<string> trains
    )
    {
        if (AnswersFile.Under(featuresDir).Count == 0)
            return [];
        var read = await FeatureDirectory
            .ReadFeaturesAsync(featuresDir, glossaryPath, trains)
            .ConfigureAwait(false);
        var (examples, problems) = await DecisionExamples
            .ReadAsync(read.Glossary.Inner, read.Features)
            .ConfigureAwait(false);
        if (problems.Count > 0)
            return [.. problems];
        var (stale, judged) = await DecisionEval
            .CheckAsync(featuresDir, examples, model: null)
            .ConfigureAwait(false);
        var below = await DecisionEval
            .ReportAsync(judged, read.Glossary.Inner.Decisions.Values, TextWriter.Null)
            .ConfigureAwait(false);
        return [.. stale, .. below];
    }

    private static async Task<int> CheckAsync(
        Arguments args,
        IReadOnlyList<DecisionExample> examples,
        IEnumerable<Trax.StateMachine.Features.DeclaredDecision> decisions,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        if (examples.Count > 0 && AnswersFile.Under(args.FeaturesDir).Count == 0)
        {
            await stderr
                .WriteLineAsync(
                    $"{args.FeaturesDir} has scenarios that name a decision's outcome and no answers recorded for them. Run `trax machine eval` and commit the .answers files it writes."
                )
                .ConfigureAwait(false);
            return 1;
        }
        var (stale, judged) = await DecisionEval
            .CheckAsync(args.FeaturesDir, examples, args.Model)
            .ConfigureAwait(false);
        var below = await DecisionEval.ReportAsync(judged, decisions, stdout).ConfigureAwait(false);
        foreach (var line in stale.Concat(below))
            await stderr.WriteLineAsync(line).ConfigureAwait(false);
        if (stale.Count > 0)
            await stderr
                .WriteLineAsync(
                    "Run `trax machine eval` to ask the decider again, and commit the .answers files it writes."
                )
                .ConfigureAwait(false);
        return stale.Count > 0 || below.Count > 0 ? 1 : 0;
    }

    // The decider to ask and the model to record, from --decider or from System One's options; null once why not is
    // written to stderr.
    private static async Task<(IDecider Decider, string Model)?> DeciderAsync(
        Arguments args,
        Func<SystemOneOptions, IDecider>? connect,
        TextWriter stderr
    )
    {
        if (args.DeciderAssembly is null)
        {
            if (
                await OptionsAsync(args, stderr).ConfigureAwait(false) is not { } options
                || args.Model is not { } model
            )
                return null;
            try
            {
                return ((connect ?? (o => new SystemOneDecider(o)))(options), model);
            }
            catch (ArgumentException ex)
            {
                await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
                return null;
            }
        }
        if (!string.IsNullOrWhiteSpace(args.Endpoint))
        {
            await stderr
                .WriteLineAsync(
                    "Give --endpoint to ask System One, or --decider to ask a decider from an assembly, not both."
                )
                .ConfigureAwait(false);
            return null;
        }
        if (string.IsNullOrWhiteSpace(args.Model))
        {
            await stderr
                .WriteLineAsync(
                    "Give the --model to record, pinned to a version: the decider's own name for what answers, which an answer that names its model replaces."
                )
                .ConfigureAwait(false);
            return null;
        }
        try
        {
            return (DeciderLoader.Load(args.DeciderAssembly, args.DeciderType), args.Model);
        }
        catch (InvalidOperationException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return null;
        }
        catch (System.Reflection.TargetInvocationException ex)
        {
            await stderr
                .WriteLineAsync(
                    $"The decider's constructor failed: {ex.InnerException?.Message ?? ex.Message}"
                )
                .ConfigureAwait(false);
            return null;
        }
    }

    // The decider's options, once the endpoint and model are given and the endpoint is allowed; null once why not is
    // written to stderr.
    private static async Task<SystemOneOptions?> OptionsAsync(Arguments args, TextWriter stderr)
    {
        if (string.IsNullOrWhiteSpace(args.Endpoint))
        {
            await stderr
                .WriteLineAsync(
                    "Give the decider's --endpoint. It is read from the command line only, never from the lexicon."
                )
                .ConfigureAwait(false);
            return null;
        }
        if (string.IsNullOrWhiteSpace(args.Model))
        {
            await stderr
                .WriteLineAsync("Give the --model to ask, pinned to a version.")
                .ConfigureAwait(false);
            return null;
        }
        if (!Uri.TryCreate(args.Endpoint, UriKind.Absolute, out var endpoint))
        {
            await stderr
                .WriteLineAsync($"--endpoint '{args.Endpoint}' is not an absolute URL.")
                .ConfigureAwait(false);
            return null;
        }
        if (!endpoint.IsLoopback && !args.AllowRemote)
        {
            await stderr
                .WriteLineAsync(
                    $"--endpoint {endpoint} is not on this machine, and asking it sends the features' text there. "
                        + "Pass --allow-remote to send it."
                )
                .ConfigureAwait(false);
            return null;
        }
        var key = Environment.GetEnvironmentVariable(args.ApiKeyEnv);
        return new SystemOneOptions
        {
            Endpoint = endpoint,
            Model = args.Model,
            ApiKey = string.IsNullOrWhiteSpace(key) ? null : key,
        };
    }

    // Writes one answers file beside each feature file with a case, and removes any other under the directory: an
    // answers file with no case left would only be stale.
    private static async Task<List<string>> WriteAsync(
        string featuresDir,
        IReadOnlyList<AnswerEntry> entries
    )
    {
        var changes = new List<string>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in entries.GroupBy(e => e.Key.Feature, StringComparer.Ordinal))
        {
            var file = AnswersFile.For(feature.Key);
            written.Add(file);
            var path = Path.Combine(featuresDir, file);
            var text = AnswersFile.Write(feature);
            var before = File.Exists(path)
                ? await File.ReadAllTextAsync(path).ConfigureAwait(false)
                : null;
            if (string.Equals(before, text, StringComparison.Ordinal))
                continue;
            await File.WriteAllTextAsync(
                    path,
                    text,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
                )
                .ConfigureAwait(false);
            changes.Add($"{(before is null ? "wrote" : "updated")} {file}");
        }
        foreach (var stale in AnswersFile.Under(featuresDir).Where(f => !written.Contains(f)))
        {
            File.Delete(Path.Combine(featuresDir, stale));
            changes.Add($"removed {stale}");
        }
        return changes;
    }
}

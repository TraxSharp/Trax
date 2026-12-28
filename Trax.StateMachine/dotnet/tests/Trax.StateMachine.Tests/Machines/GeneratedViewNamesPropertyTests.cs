using System.Diagnostics;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Trax.Core.Extensions;
using Trax.StateMachine.Client;
using Trax.StateMachine.Tests.Helpers;

namespace Trax.StateMachine.Tests.Machines;

/// <summary>
/// The C# view <c>generateCSharpView</c> writes (<c>ts/src/codegen/csharp.ts</c>), over IRs whose states, triggers,
/// fields and nested records are named from C# keywords, the members every record and the client declare, casings
/// of one word, and short identifiers. For every IR the emitter either refuses it with a sentence or writes a view
/// that compiles against Trax.StateMachine.Client. The example tests in <c>csharp.test.ts</c> each pin one refusal,
/// and <see cref="GeneratedViewDriftTests"/> holds the committed views; this covers the combinations nobody listed.
///
/// <para>The IRs are drawn from a fixed seed, so a failure names an IR that fails every run. Pin it as an example in
/// <c>csharp.test.ts</c> before fixing the emitter.</para>
/// </summary>
[Category(Categories.CrossEngine)]
public class GeneratedViewNamesPropertyTests
{
    private const int Cases = 300;
    private const int Seed = 20261228;
    private static readonly TimeSpan NodeTimeout = TimeSpan.FromMinutes(3);

    // Names that would break a view: keywords, the members every record and the client declare, the enum's value
    // field, the suffixes the view adds, and casings of one word.
    private static readonly string[] Hostile =
    [
        "class",
        "int",
        "string",
        "object",
        "event",
        "namespace",
        "value",
        "value__",
        "Value",
        "Equals",
        "ToString",
        "GetHashCode",
        "EqualityContract",
        "Clone",
        "Deconstruct",
        "GetType",
        "PrintMembers",
        "Json",
        "Create",
        "Controller",
        "View",
        "State",
        "Changed",
        "StartAsync",
        "RetryAsync",
        "AvailableTriggers",
        "Dispose",
        "ContextIn",
        "Context",
        "Input",
        "Item",
        "Machine",
        "Client",
        "Trigger",
        "Send",
        "CanSend",
        "Foo",
        "foo",
        "FOO",
        "foo_bar",
        "fooBar",
        "FooContext",
        "_",
        "_x",
        "x1",
        "A",
        "a",
        "B",
    ];

    private static readonly string[] Ids =
    [
        "a",
        "client",
        "machine",
        "foo",
        "foo-bar",
        "state",
        "a-b",
    ];

    [Test]
    public async Task The_emitter_refuses_an_IR_or_writes_a_view_that_compiles()
    {
        var random = new Random(Seed);
        var irs = Enumerable.Range(0, Cases).Select(_ => Draw(random).ToJsonString()).ToList();

        var results = await GenerateAsync(irs);

        var failures = new List<string>();
        var written = 0;
        for (var i = 0; i < irs.Count; i++)
        {
            var result = results[i].NotNull().AsObject();
            if (result["error"] is { } error)
            {
                // A refusal is a sentence a person can act on, not a crash of the emitter.
                var message = error.GetValue<string>();
                if (
                    message.Length < 20
                    || message.Contains("is not a function", StringComparison.Ordinal)
                )
                    failures.Add($"{irs[i]}\n  threw: {message}");
                continue;
            }
            written++;
            var errors = Compile(result["view"].NotNull().GetValue<string>());
            if (errors.Count > 0)
                failures.Add($"{irs[i]}\n  {string.Join("\n  ", errors)}");
        }

        failures
            .Should()
            .BeEmpty("every IR the emitter does not refuse writes a view that compiles");
        // Most draws are refused for a clash; enough are written that the compile is what the property tests.
        written.Should().BeGreaterThan(Cases / 10);
    }

    // An IR: one to three states and triggers, each state's context and some triggers' inputs holding drawn fields,
    // one of them a record of drawn fields, and a transition on each trigger.
    private static JsonObject Draw(Random random)
    {
        var states = Distinct(random, random.Next(1, 4));
        var triggers = Distinct(random, random.Next(1, 4));
        var context = new JsonObject();
        foreach (var state in states)
            context[state] = new JsonObject { ["fields"] = Fields(random, depth: 0) };
        var inputs = new JsonObject();
        foreach (var trigger in triggers.Where(_ => random.Next(2) == 0))
            inputs[trigger] = new JsonObject { ["fields"] = Fields(random, depth: 0) };
        var transitions = new JsonArray(
            triggers
                .Select(
                    (trigger, i) =>
                        (JsonNode)
                            new JsonObject
                            {
                                ["from"] = states[0],
                                ["to"] = states[i % states.Count],
                                ["trigger"] = trigger,
                            }
                )
                .ToArray()
        );
        return new JsonObject
        {
            ["committedStates"] = new JsonArray(),
            ["context"] = context,
            ["id"] = Ids[random.Next(Ids.Length)],
            ["initialContext"] = new JsonObject(),
            ["initialState"] = states[0],
            ["inputs"] = inputs,
            ["states"] = new JsonArray(states.Select(s => (JsonNode)s).ToArray()),
            ["transitions"] = transitions,
            ["triggers"] = new JsonArray(triggers.Select(t => (JsonNode)t).ToArray()),
            ["version"] = 1,
        };
    }

    private static List<string> Distinct(Random random, int count) =>
        Enumerable
            .Range(0, count * 3)
            .Select(_ => Name(random))
            .Where(name => !name.StartsWith('_') || name.Length > 1)
            .Distinct(StringComparer.Ordinal)
            .Take(count)
            .DefaultIfEmpty("A")
            .ToList();

    private static string Name(Random random) =>
        random.Next(3) == 0
            ? new string(
                Enumerable
                    .Range(0, random.Next(1, 4))
                    .Select(i => (i == 0 ? "abAB" : "abAB01")[random.Next(i == 0 ? 4 : 6)])
                    .ToArray()
            )
            : Hostile[random.Next(Hostile.Length)];

    private static JsonArray Fields(Random random, int depth)
    {
        var fields = new JsonArray();
        foreach (var name in Distinct(random, random.Next(0, 4)))
        {
            var field = new JsonObject
            {
                ["constraints"] = new JsonArray(),
                ["name"] = name,
                ["nullable"] = random.Next(2) == 0,
            };
            if (depth < 2 && random.Next(3) == 0)
            {
                field["type"] = "object";
                field["fields"] = Fields(random, depth + 1);
            }
            else
                field["type"] = random.Next(2) == 0 ? "string" : "integer";
            fields.Add(field);
        }
        return fields;
    }

    // The node script: reads the IRs, writes each one's view or the message it was refused with.
    private static string Script(Uri loader) =>
        $$"""
            import { readFileSync, writeFileSync } from "node:fs";
            import { loadEngine } from {{JsonValue.Create(loader.AbsoluteUri).ToJsonString()}};
            const [input, output, engineSrc] = process.argv.slice(2);
            const { generateCSharpView } = await loadEngine(engineSrc);
            const results = JSON.parse(readFileSync(input, "utf8")).map((text) => {
              try {
                return { view: generateCSharpView(JSON.parse(text), { namespace: "Drawn.Views", irText: text, irHash: "0".repeat(64) }) };
              } catch (error) {
                return { error: error instanceof Error ? error.message : String(error) };
              }
            });
            writeFileSync(output, JSON.stringify(results));
            """;

    // Every IR through generateCSharpView in one node process: its view, or the message it was refused with.
    private static async Task<JsonArray> GenerateAsync(IReadOnlyList<string> irs)
    {
        var dir = Directory.CreateTempSubdirectory("trax-view-names-").FullName;
        try
        {
            var input = Path.Combine(dir, "irs.json");
            var output = Path.Combine(dir, "views.json");
            var script = Path.Combine(dir, "generate.mjs");
            await File.WriteAllTextAsync(
                    input,
                    new JsonArray(irs.Select(i => (JsonNode)i).ToArray()).ToJsonString()
                )
                .ConfigureAwait(false);
            var loader = new Uri(
                Path.Combine(FixturePaths.TypeScriptEngineRoot, "tools", "lib", "engine-loader.mjs")
            );
            await File.WriteAllTextAsync(script, Script(loader)).ConfigureAwait(false);
            await RunNodeAsync(script, input, output).ConfigureAwait(false);
            return JsonNode
                .Parse(await File.ReadAllTextAsync(output).ConfigureAwait(false))
                .NotNull()
                .AsArray();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Runs the script under node, which must exit 0 within NodeTimeout.
    private static async Task RunNodeAsync(string script, string input, string output)
    {
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = FixturePaths.TypeScriptEngineRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (
            var arg in new[]
            {
                script,
                input,
                output,
                Path.Combine(FixturePaths.TypeScriptEngineRoot, "src"),
            }
        )
            start.ArgumentList.Add(arg);
        Process process;
        try
        {
            process = Process.Start(start).NotNull();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Fail("node is not on PATH, and the property runs the TypeScript emitter.");
            throw;
        }
        using (process)
        {
            var stderr = process.StandardError.ReadToEndAsync();
            // The test owns its wait (ADR 0014): the emitter answers well within it, or the test fails.
            if (!process.WaitForExit(NodeTimeout))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"the emitter did not finish within {NodeTimeout}.");
            }
            process.ExitCode.Should().Be(0, await stderr.ConfigureAwait(false));
        }
    }

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
            .Split(Path.PathSeparator)
            .Append(typeof(ServerMachineController).Assembly.Location)
            .Append(typeof(IrMachine).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList()
    );

    private static List<string> Compile(string source) =>
        CSharpCompilation
            .Create(
                "DrawnView",
                [CSharpSyntaxTree.ParseText(source)],
                References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            )
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"{d.Id}: {d.GetMessage()} ({d.Location.GetLineSpan().StartLinePosition})")
            .ToList();
}

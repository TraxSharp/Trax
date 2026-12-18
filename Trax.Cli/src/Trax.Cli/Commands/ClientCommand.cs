using System.CommandLine;
using Trax.Cli.Clients;
using Trax.Cli.Generator;
using Trax.Cli.Machines;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Trax.Cli.Commands;

/// <summary>
/// <c>trax client</c>: generates a frontend's client from the client manifest a host exports
/// (<c>--trax-export-client</c>), or with <c>--check</c> fails when the committed client is not what the manifest
/// generates. It reads only the file: no host, no database, no credential.
/// </summary>
internal static class ClientCommand
{
    public static Command Create()
    {
        var options = new ClientOptions();
        var command = new Command(
            "client",
            "Generate a frontend's typed client from the host's client manifest, or check the committed one."
        )
        {
            options.Target,
            options.Manifest,
            options.Operations,
            options.Output,
            options.Check,
            options.Specifier,
            options.ToolsDir,
            options.Documents,
            options.Lang,
            options.Namespace,
            options.Node,
            options.Schema,
            options.Name,
        };
        command.SetAction((parseResult, _) => options.Invoke(parseResult));
        return command;
    }

    internal static async Task<int> RunAsync(
        string target,
        string? manifestPath,
        string outDir,
        bool check,
        string? specifier,
        string? toolsDir,
        INodeRunner node,
        TextWriter stdout,
        TextWriter stderr,
        IReadOnlyList<string>? documentGlobs = null
    )
    {
        try
        {
            ValidateRunArguments(target, specifier, manifestPath);
            IReadOnlyList<ClientDocumentFile>? documentFiles = null;
            IReadOnlyList<string>? editorGlobs = null;
            if (documentGlobs is { Count: > 0 })
            {
                var cwd = Directory.GetCurrentDirectory();
                // The schema written for the editor is a .graphql file too: never read it as a document.
                documentFiles = await ReadDocumentsAsync(
                        documentGlobs,
                        Path.GetFullPath(Path.Combine(outDir, ClientGenerator.EditorSchemaFileName))
                    )
                    .ConfigureAwait(false);
                editorGlobs = documentGlobs.Select(g => Glob.RelativeTo(cwd, outDir, g)).ToList();
            }
            var options = new ClientGenerateOptions(
                ClientManifest.Read(
                    await File.ReadAllTextAsync(manifestPath).ConfigureAwait(false)
                ),
                specifier ?? ClientGenerator.DefaultSpecifier,
                toolsDir,
                documentFiles,
                editorGlobs
            );
            var generator = new ClientGenerator(node);

            if (check)
                return await ReportDriftAsync(
                        await generator.CheckAsync(options, outDir).ConfigureAwait(false),
                        $"The client in {outDir} is what the manifest generates.",
                        "The client is stale: export the manifest from the host again and run 'trax client'.",
                        stdout,
                        stderr
                    )
                    .ConfigureAwait(false);

            return await ReportWrittenAsync(
                    await generator.WriteAsync(options, outDir).ConfigureAwait(false),
                    outDir,
                    stdout
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    internal static async Task<int> RunOperationsAsync(
        string? manifestPath,
        string schemaPath,
        string outDir,
        bool check,
        IReadOnlyList<string> documentGlobs,
        string? lang,
        string? @namespace,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        try
        {
            var language = ValidateOperationsArguments(
                manifestPath,
                schemaPath,
                documentGlobs,
                lang,
                @namespace
            );
            var ns = @namespace ?? ClientGenerator.DefaultOperationsNamespace;
            var options = new OperationsGenerateOptions(
                await File.ReadAllTextAsync(schemaPath).ConfigureAwait(false),
                await ReadDocumentsAsync(documentGlobs, Path.GetFullPath(schemaPath))
                    .ConfigureAwait(false)
            );

            if (check)
            {
                var drift = await (
                    language == OperationsLanguage.CSharp
                        ? ClientGenerator.CheckCSharpAsync(options, ns, outDir)
                        : ClientGenerator.CheckAsync(options, outDir)
                ).ConfigureAwait(false);
                return await ReportDriftAsync(
                        drift,
                        $"The client in {outDir} is what the documents generate.",
                        "The client is stale: run 'trax client --operations' again after changing a document or the schema.",
                        stdout,
                        stderr
                    )
                    .ConfigureAwait(false);
            }

            var written = await (
                language == OperationsLanguage.CSharp
                    ? ClientGenerator.WriteCSharpAsync(options, ns, outDir)
                    : ClientGenerator.WriteAsync(options, outDir)
            ).ConfigureAwait(false);
            return await ReportWrittenAsync(written, outDir, stdout).ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    internal static async Task<int> RunSchemaAsync(
        string schemaPath,
        string outDir,
        bool check,
        IReadOnlyList<string> documentGlobs,
        string? @namespace,
        string? name,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        try
        {
            if (documentGlobs.Count == 0)
                throw new InvalidOperationException(
                    "--schema generates a client for the documents the app wrote: name them with --documents."
                );
            if (!File.Exists(schemaPath))
                throw new InvalidOperationException($"No schema at {schemaPath}.");
            var clientName =
                name
                ?? NamingConventions.ToPascalCase(Path.GetFileNameWithoutExtension(schemaPath));
            var options = new SchemaClientOptions(
                await File.ReadAllTextAsync(schemaPath).ConfigureAwait(false),
                await ReadDocumentsAsync(documentGlobs, Path.GetFullPath(schemaPath))
                    .ConfigureAwait(false),
                clientName
            );
            var ns = @namespace ?? $"{clientName}.Client";

            if (check)
                return await ReportDriftAsync(
                        await ClientGenerator
                            .CheckSchemaCSharpAsync(options, ns, outDir)
                            .ConfigureAwait(false),
                        $"The client in {outDir} is what the documents generate.",
                        "The client is stale: run 'trax client --schema' again after changing a document or the schema.",
                        stdout,
                        stderr
                    )
                    .ConfigureAwait(false);
            return await ReportWrittenAsync(
                    await ClientGenerator
                        .WriteSchemaCSharpAsync(options, ns, outDir)
                        .ConfigureAwait(false),
                    outDir,
                    stdout
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    internal static async Task<int> RunManifestCSharpAsync(
        string manifestPath,
        string outDir,
        bool check,
        IReadOnlyList<string> documentGlobs,
        string? @namespace,
        string name,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        try
        {
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException($"No client manifest at {manifestPath}.");
            var options = new ManifestCSharpOptions(
                ClientManifest.Read(
                    await File.ReadAllTextAsync(manifestPath).ConfigureAwait(false)
                ),
                documentGlobs.Count == 0
                    ? null
                    : await ReadDocumentsAsync(
                            documentGlobs,
                            Path.GetFullPath(
                                Path.Combine(outDir, ClientGenerator.DocumentsFileName)
                            )
                        )
                        .ConfigureAwait(false),
                name
            );
            var ns = @namespace ?? $"{name}.Client";
            if (check)
                return await ReportDriftAsync(
                        await ClientGenerator
                            .CheckManifestCSharpAsync(options, ns, outDir)
                            .ConfigureAwait(false),
                        $"The client in {outDir} is what the manifest generates.",
                        "The client is stale: export the manifest from the host again and run 'trax client --target dotnet'.",
                        stdout,
                        stderr
                    )
                    .ConfigureAwait(false);
            return await ReportWrittenAsync(
                    await ClientGenerator
                        .WriteManifestCSharpAsync(options, ns, outDir)
                        .ConfigureAwait(false),
                    outDir,
                    stdout
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    // Why the options given with --target dotnet --manifest cannot be, or null when they can.
    private static string? ManifestCSharpConflict(ClientOptions options, ParseResult parseResult)
    {
        if (parseResult.GetValue(options.Operations) is not null)
            return "--target dotnet --manifest generates from the manifest: leave out --operations.";
        if (
            parseResult.GetValue(options.Lang) is not null
            || parseResult.GetValue(options.Specifier) is not null
            || parseResult.GetValue(options.ToolsDir) is not null
            || parseResult.GetValue(options.Node) is not null
        )
            return "--lang, --specifier, --tools-dir and --node are for the TypeScript clients; --target dotnet writes C#.";
        if (parseResult.GetValue(options.Name) is null)
            return "--target dotnet --manifest names the client after --name: give it, such as --name Shop.";
        return null;
    }

    // Why the options given beside --schema cannot be, or null when they can.
    private static string? SchemaConflict(ClientOptions options, ParseResult parseResult)
    {
        var target = parseResult.GetResult(options.Target);
        if (target is { Implicit: false } && parseResult.GetValue(options.Target) is not "dotnet")
            return "--schema writes a .NET client over Trax.Client: give --target dotnet, or leave --target out.";
        if (
            parseResult.GetValue(options.Manifest) is not null
            || parseResult.GetValue(options.Operations) is not null
        )
            return "--schema generates from the schema and the documents alone: leave out --manifest and --operations.";
        if (
            parseResult.GetValue(options.Lang) is not null
            || parseResult.GetValue(options.Specifier) is not null
            || parseResult.GetValue(options.ToolsDir) is not null
        )
            return "--lang, --specifier and --tools-dir are for the TypeScript clients; --schema writes C#.";
        return null;
    }

    private static void ValidateRunArguments(
        string target,
        string? specifier,
        [System.Diagnostics.CodeAnalysis.NotNull] string? manifestPath
    )
    {
        if (string.Equals(target, "dotnet", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "--target dotnet writes the client of a host's manifest (--manifest) or of a schema (--schema): name one."
            );
        if (!string.Equals(target, "react", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"--target '{target}' is not one trax client generates. Use react, or dotnet with --manifest or --schema."
            );
        if (specifier is not null && !MachineGenerator.IsModuleSpecifier(specifier))
            throw new InvalidOperationException(
                $"--specifier '{specifier}' is not an npm package name with an optional subpath."
            );
        if (manifestPath is null)
            throw new InvalidOperationException(
                "Name the host's client manifest with --manifest, or the operations schema with --operations."
            );
        if (!File.Exists(manifestPath))
            throw new InvalidOperationException($"No client manifest at {manifestPath}.");
    }

    private static OperationsLanguage ValidateOperationsArguments(
        string? manifestPath,
        string schemaPath,
        IReadOnlyList<string> documentGlobs,
        string? lang,
        string? @namespace
    )
    {
        var language = lang switch
        {
            null or "typescript" => OperationsLanguage.TypeScript,
            "csharp" => OperationsLanguage.CSharp,
            _ => throw new InvalidOperationException(
                $"--lang '{lang}' is not one trax client writes. Use typescript or csharp."
            ),
        };
        if (@namespace is not null && language != OperationsLanguage.CSharp)
            throw new InvalidOperationException(
                "--namespace names the C# client's namespace; give it with --lang csharp."
            );
        if (manifestPath is not null)
            throw new InvalidOperationException(
                "--operations generates the operations client, which reads no manifest; leave out --manifest."
            );
        if (documentGlobs.Count == 0)
            throw new InvalidOperationException(
                "--operations needs the documents it generates functions for: name them with --documents."
            );
        if (!File.Exists(schemaPath))
            throw new InvalidOperationException($"No operations schema at {schemaPath}.");
        return language;
    }

    // Prints each drifted file, then whether the client is current: 0 when it is, 1 when it is stale.
    private static async Task<int> ReportDriftAsync(
        IReadOnlyList<ClientDrift> drift,
        string currentMessage,
        string staleMessage,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        foreach (var file in drift)
            await stdout
                .WriteLineAsync(
                    $"  {(file.Status == DriftStatus.Missing ? "MISSING" : "DRIFT"), -8}{file.Path}"
                )
                .ConfigureAwait(false);
        if (drift.Count == 0)
        {
            await stdout.WriteLineAsync(currentMessage).ConfigureAwait(false);
            return 0;
        }
        await stderr.WriteLineAsync(staleMessage).ConfigureAwait(false);
        return 1;
    }

    private static async Task<int> ReportWrittenAsync(
        IReadOnlyList<ClientFile> written,
        string outDir,
        TextWriter stdout
    )
    {
        foreach (var file in written)
            await stdout.WriteLineAsync($"  {file.Path}").ConfigureAwait(false);
        await stdout
            .WriteLineAsync($"Generated {written.Count} file(s) in {outDir}.")
            .ConfigureAwait(false);
        return 0;
    }

    // The .graphql files the globs match under the current directory, by their path relative to it, never `exclude`
    // (a schema written as a .graphql file a glob would match too). The two are compared with their links resolved
    // and spelled as on disk, since the matches are under the working directory, which is reported that way, and
    // `exclude` may not be.
    private static async Task<List<ClientDocumentFile>> ReadDocumentsAsync(
        IReadOnlyList<string> globs,
        string exclude
    )
    {
        var cwd = Directory.GetCurrentDirectory();
        exclude = Glob.Resolved(exclude);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var glob in globs)
        {
            var matches = Glob.Files(cwd, glob)
                .Where(f => !string.Equals(Glob.Resolved(f), exclude, StringComparison.Ordinal))
                .ToList();
            if (matches.Count == 0)
                throw new InvalidOperationException(
                    $"--documents '{glob}' matches no file under {cwd}."
                );
            found.UnionWith(matches);
        }
        var files = new List<ClientDocumentFile>();
        foreach (var path in found)
            files.Add(
                new ClientDocumentFile(
                    Path.GetRelativePath(cwd, path).Replace('\\', '/'),
                    await File.ReadAllTextAsync(path).ConfigureAwait(false)
                )
            );
        return files;
    }

    private static async Task<int> RefuseAsync(string message, TextWriter stderr)
    {
        await stderr.WriteLineAsync(message).ConfigureAwait(false);
        return 1;
    }

    // The options of 'trax client', and the action that reads them.
    private sealed class ClientOptions
    {
        public Option<string> Target { get; } =
            new("--target")
            {
                Description =
                    "The framework the client is for: react (default), or dotnet with --manifest (a host's client) "
                    + "or --schema.",
                DefaultValueFactory = _ => "react",
            };
        public Option<FileInfo?> Manifest { get; } =
            new("--manifest")
            {
                Description =
                    "The client manifest the host exported with --trax-export-client. Required unless --operations is given.",
            };
        public Option<FileInfo?> Operations { get; } =
            new("--operations")
            {
                Description =
                    "The operations schema, as SDL, in place of --manifest: generates a client for documents that reach "
                    + "only operations and the operator's streams, as the operations console's do, and the "
                    + "console-documents.json a host registers them from. Needs --documents.",
            };
        public Option<DirectoryInfo> Output { get; } =
            new("--out")
            {
                Description =
                    "The directory the client is written to, inside the frontend's source (src/trax).",
                Required = true,
            };
        public Option<bool> Check { get; } =
            new("--check")
            {
                Description =
                    "Write nothing; exit 1 when the client in --out is not what the manifest generates.",
            };
        public Option<string?> Specifier { get; } =
            new("--specifier")
            {
                Description =
                    "The module the client imports the runtime from (default @traxsharp/state-machine).",
            };
        public Option<DirectoryInfo?> ToolsDir { get; } =
            new("--tools-dir")
            {
                Description =
                    "The engine's tools/ directory, when this trax has no generators bundled (built from source).",
            };
        public Option<string[]> Documents { get; } =
            new("--documents")
            {
                Description =
                    "A glob of the .graphql documents the frontend wrote (src/**/*.graphql), relative to the current "
                    + "directory. Repeatable. Writes a typed function per operation and trax.documents.json, which the "
                    + "host names in ClientDocuments(path).",
                AllowMultipleArgumentsPerToken = false,
            };
        public Option<string?> Lang { get; } =
            new("--lang")
            {
                Description =
                    "With --operations, the language of the client: typescript (default) or csharp, a client over "
                    + "Trax.Client for a .NET operator frontend.",
            };
        public Option<string?> Namespace { get; } =
            new("--namespace")
            {
                Description =
                    $"With --operations --lang csharp, the namespace of the client (default {ClientGenerator.DefaultOperationsNamespace}); "
                    + "with --schema or --target dotnet --manifest, its namespace (default <Name>.Client).",
            };
        public Option<FileInfo?> Schema { get; } =
            new("--schema")
            {
                Description =
                    "A GraphQL schema the app calls but does not host, as SDL: writes a .NET client over Trax.Client "
                    + "for the documents --documents names (TraxDocument records and a typed I<Name>Client). Implies --target dotnet.",
            };
        public Option<string?> Name { get; } =
            new("--name")
            {
                Description =
                    "With --schema, the client's name: Tracker writes ITrackerClient (default: the schema file's name in "
                    + "PascalCase). With --target dotnet --manifest, required: Shop writes ShopClient.",
            };
        public Option<string?> Node { get; } =
            new("--node")
            {
                Description =
                    "The node executable that generates the twins: an absolute path, or a name on PATH (default: node).",
            };

        private Task<int> InvokeManifestCSharp(
            ParseResult parseResult,
            FileInfo manifest,
            TextWriter stdout,
            TextWriter stderr
        ) =>
            ManifestCSharpConflict(this, parseResult) is { } refused
                ? RefuseAsync(refused, stderr)
                : RunManifestCSharpAsync(
                    manifest.FullName,
                    parseResult.GetRequiredValue(Output).FullName,
                    parseResult.GetValue(Check),
                    parseResult.GetValue(Documents) ?? [],
                    parseResult.GetValue(Namespace),
                    parseResult.GetValue(Name).NotNull(),
                    stdout,
                    stderr
                );

        public Task<int> Invoke(ParseResult parseResult)
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            if (parseResult.GetValue(Schema) is { } foreign)
                return SchemaConflict(this, parseResult) is { } conflict
                    ? RefuseAsync(conflict, stderr)
                    : RunSchemaAsync(
                        foreign.FullName,
                        parseResult.GetRequiredValue(Output).FullName,
                        parseResult.GetValue(Check),
                        parseResult.GetValue(Documents) ?? [],
                        parseResult.GetValue(Namespace),
                        parseResult.GetValue(Name),
                        stdout,
                        stderr
                    );
            if (
                parseResult.GetValue(Target) is "dotnet"
                && parseResult.GetValue(Manifest) is { } manifest
            )
                return InvokeManifestCSharp(parseResult, manifest, stdout, stderr);
            if (parseResult.GetValue(Name) is not null)
                return RefuseAsync(
                    "--name names a .NET client; give it with --schema, or with --target dotnet --manifest.",
                    stderr
                );
            return parseResult.GetValue(Operations) is { } schema
                    ? RunOperationsAsync(
                        parseResult.GetValue(Manifest)?.FullName,
                        schema.FullName,
                        parseResult.GetRequiredValue(Output).FullName,
                        parseResult.GetValue(Check),
                        parseResult.GetValue(Documents) ?? [],
                        parseResult.GetValue(Lang),
                        parseResult.GetValue(Namespace),
                        stdout,
                        stderr
                    )
                : parseResult.GetValue(Lang) is not null
                || parseResult.GetValue(Namespace) is not null
                    ? RefuseAsync(
                        "--lang and --namespace choose the operations client's language; give them with --operations.",
                        stderr
                    )
                : RunAsync(
                    parseResult.GetValue(Target) ?? "react",
                    parseResult.GetValue(Manifest)?.FullName,
                    parseResult.GetRequiredValue(Output).FullName,
                    parseResult.GetValue(Check),
                    parseResult.GetValue(Specifier),
                    parseResult.GetValue(ToolsDir)?.FullName,
                    new NodeRunner(parseResult.GetValue(Node) ?? "node"),
                    stdout,
                    stderr,
                    parseResult.GetValue(Documents) ?? []
                );
        }
    }
}

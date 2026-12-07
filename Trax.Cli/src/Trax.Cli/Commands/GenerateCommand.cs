using System.CommandLine;
using Trax.Cli.Generator;
using Trax.Cli.Generator.Contracts;
using Trax.Cli.Models;
using Trax.Cli.Schema;
using Trax.Cli.Schema.GraphQL;
using Trax.Cli.Schema.OpenApi;

namespace Trax.Cli.Commands;

public static class GenerateCommand
{
    public static Command Create()
    {
        var schemaOption = new Option<FileInfo>("--schema")
        {
            Description = "Path to the schema file (.graphql, .gql, .json, .yaml, .yml)",
            Required = true,
        };

        var outputOption = new Option<DirectoryInfo>("--output")
        {
            Description = "Output directory for the generated project",
            Required = true,
        };

        var nameOption = new Option<string>("--name")
        {
            Description = "Project name (used for namespace and csproj)",
            Required = true,
        };

        var typeOption = CreateTypeOption();

        var forceOption = CreateForceOption();
        var contractOption = CreateContractOption();
        var checkOption = CreateCheckOption();
        var pathOption = CreatePathOption();

        var command = new Command("generate", "Generate a Trax API project from a schema file")
        {
            schemaOption,
            outputOption,
            nameOption,
            typeOption,
            forceOption,
            contractOption,
            checkOption,
            pathOption,
        };

        command.SetAction(
            (parseResult, _) =>
            {
                return HandleAsync(
                    parseResult.GetRequiredValue(schemaOption),
                    parseResult.GetRequiredValue(outputOption),
                    parseResult.GetRequiredValue(nameOption),
                    parseResult.GetValue(typeOption),
                    parseResult.GetValue(forceOption),
                    parseResult.InvocationConfiguration.Output,
                    parseResult.InvocationConfiguration.Error,
                    contract: parseResult.GetValue(contractOption),
                    check: parseResult.GetValue(checkOption),
                    path: parseResult.GetValue(pathOption)
                );
            }
        );

        return command;
    }

    private static Option<bool> CreateContractOption() =>
        new("--contract")
        {
            Description =
                "Serve the GraphQL file as a contract schema, as written, at /<file name>/graphql (or --path): a train per query and "
                + "mutation field, a topic train and an answering train per subscription field, and the "
                + "AddContractSchema registration mapping every field",
        };

    private static Option<string?> CreateTypeOption() =>
        new("--type")
        {
            Description =
                "Schema type: graphql or openapi (auto-detected from extension if omitted)",
        };

    private static Option<string?> CreatePathOption() =>
        new("--path")
        {
            Description =
                "With --contract: the path the hub serves the file at, such as /ollo/graphql (default: /<file name>/graphql)",
        };

    private static Option<bool> CreateCheckOption() =>
        new("--check")
        {
            Description =
                "Implies --contract. Write nothing: exit 1 when the file changed since the hub in --output was "
                + "generated and a field has no train, or a mapping names a field the file no longer declares",
        };

    private static Option<bool> CreateForceOption() =>
        new("--force")
        {
            Description =
                "Replace the output directory if it exists, once generation has succeeded (refused for the current directory, its parents, or a git repository)",
        };

    // Returns the exit code as well as setting Environment.ExitCode: Program returns InvokeAsync's
    // result, which wins over Environment.ExitCode, so an action that only set it exited 0.
    internal static async Task<int> HandleAsync(
        FileInfo schema,
        DirectoryInfo output,
        string name,
        string? type,
        bool force,
        TextWriter stdout,
        TextWriter stderr,
        TraxProjectGenerator? generator = null,
        bool contract = false,
        bool check = false,
        string? path = null
    )
    {
        var refusal = PathRefusal(path, contract || check);
        if (refusal is not null)
        {
            await stderr.WriteLineAsync(refusal).ConfigureAwait(false);
            return Fail();
        }
        if (contract || check)
            return await HandleContractAsync(
                    schema,
                    output,
                    name,
                    type,
                    force,
                    check,
                    path,
                    stdout,
                    stderr,
                    generator
                )
                .ConfigureAwait(false);
        return await HandleScaffoldAsync(
                schema,
                output,
                name,
                type,
                force,
                stdout,
                stderr,
                generator
            )
            .ConfigureAwait(false);
    }

    // --path names where a contract schema is served, so it needs --contract, and is a route, so it starts with '/'
    // as ContractSchemaBuilder.At requires.
    private static string? PathRefusal(string? path, bool contract) =>
        path switch
        {
            null => null,
            _ when !contract =>
                "--path is the path a contract schema is served at: use it only with --contract.",
            _ when !path.StartsWith('/') =>
                $"--path '{path}' is not a path: a contract schema's path starts with '/', such as /ollo/graphql.",
            _ => null,
        };

    private static async Task<int> HandleScaffoldAsync(
        FileInfo schema,
        DirectoryInfo output,
        string name,
        string? type,
        bool force,
        TextWriter stdout,
        TextWriter stderr,
        TraxProjectGenerator? generator
    )
    {
        if (!await TraxProjectGenerator.IsDotnetAvailableAsync().ConfigureAwait(false))
        {
            await stderr
                .WriteLineAsync("The 'dotnet' CLI is not available. Please install the .NET SDK.")
                .ConfigureAwait(false);
            return Fail();
        }

        if (!schema.Exists)
        {
            await stderr
                .WriteLineAsync($"Schema file not found: {schema.FullName}")
                .ConfigureAwait(false);
            return Fail();
        }

        if (output.Exists && !force)
        {
            await stderr
                .WriteLineAsync(
                    $"Output directory already exists: {output.FullName}. Use --force to overwrite."
                )
                .ConfigureAwait(false);
            return Fail();
        }

        string schemaType;
        try
        {
            schemaType = SchemaDetector.Detect(schema.FullName, type);
        }
        catch (ArgumentException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return Fail();
        }

        if (
            !await ParseAndGenerateAsync(
                    schema,
                    output,
                    name,
                    force,
                    schemaType,
                    stdout,
                    stderr,
                    generator
                )
                .ConfigureAwait(false)
        )
            return Fail();

        await WriteNextStepsAsync(output, name, stdout).ConfigureAwait(false);
        return 0;
    }

    // Parses the schema and generates the project; false once the failure is written to stderr.
    private static async Task<bool> ParseAndGenerateAsync(
        FileInfo schema,
        DirectoryInfo output,
        string name,
        bool force,
        string schemaType,
        TextWriter stdout,
        TextWriter stderr,
        TraxProjectGenerator? generator
    )
    {
        try
        {
            ISchemaParser parser = schemaType switch
            {
                "graphql" => new GraphQLSchemaParser(stdout),
                "openapi" => new OpenApiSchemaParser(stderr),
                _ => throw new InvalidOperationException($"Unsupported schema type: {schemaType}"),
            };

            var apiSchema = await parser.ParseAsync(schema.FullName).ConfigureAwait(false);
            var subscriptions = apiSchema
                .Operations.Where(o => o.Kind == OperationKind.Subscription)
                .Select(o => o.SourceName ?? o.Name)
                .ToList();
            if (subscriptions.Count > 0)
                await stdout
                    .WriteLineAsync(
                        "Warning: subscription fields are served only from a contract schema (trax generate "
                            + $"--contract) and were skipped: {string.Join(", ", subscriptions)}."
                    )
                    .ConfigureAwait(false);
            apiSchema = TraxProjectGenerator.WithoutSubscriptions(apiSchema);

            await stdout
                .WriteLineAsync(
                    $"Parsed {apiSchema.Operations.Count} operations, "
                        + $"{apiSchema.Types.Count} types, "
                        + $"{apiSchema.Enums.Count} enums from {schemaType} schema."
                )
                .ConfigureAwait(false);

            await (generator ?? new TraxProjectGenerator())
                .GenerateAsync(apiSchema, output.FullName, name, force)
                .ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return false;
        }
    }

    private static async Task WriteNextStepsAsync(
        DirectoryInfo output,
        string name,
        TextWriter stdout
    )
    {
        await stdout
            .WriteLineAsync($"Generated Trax project at: {output.FullName}")
            .ConfigureAwait(false);
        await stdout
            .WriteLineAsync($"  {name}.Hub/     — Hub project (API + Scheduler + Dashboard)")
            .ConfigureAwait(false);
        await stdout
            .WriteLineAsync($"  {name}.Trains/  — Trains library (generated from schema)")
            .ConfigureAwait(false);
        await stdout.WriteLineAsync().ConfigureAwait(false);
        await stdout.WriteLineAsync("Next steps:").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  cd {output.FullName}/{name}.Hub").ConfigureAwait(false);
        await stdout.WriteLineAsync("  dotnet restore").ConfigureAwait(false);
        await stdout
            .WriteLineAsync("  # Fill in junction implementations (search for TODO)")
            .ConfigureAwait(false);
        await stdout.WriteLineAsync("  dotnet run").ConfigureAwait(false);
    }

    // trax generate --contract, and its --check.
    private static async Task<int> HandleContractAsync(
        FileInfo schema,
        DirectoryInfo output,
        string name,
        string? type,
        bool force,
        bool check,
        string? path,
        TextWriter stdout,
        TextWriter stderr,
        TraxProjectGenerator? generator
    )
    {
        try
        {
            if (!check)
                return await GenerateContractAsync(
                        schema,
                        output,
                        name,
                        type,
                        force,
                        path,
                        stdout,
                        generator
                    )
                    .ConfigureAwait(false);
            var contract = await ReadContractAsync(schema, type).ConfigureAwait(false);
            var registration = Path.Combine(
                output.FullName,
                $"{name}.Hub",
                new ContractWriter(contract, name).RegistrationFile
            );
            return
                await ContractCheck
                    .RunAsync(contract, registration, stdout, stderr)
                    .ConfigureAwait(false) == 0
                ? 0
                : Fail();
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return Fail();
        }
    }

    private static async Task<int> GenerateContractAsync(
        FileInfo schema,
        DirectoryInfo output,
        string name,
        string? type,
        bool force,
        string? path,
        TextWriter stdout,
        TraxProjectGenerator? generator
    )
    {
        if (!await TraxProjectGenerator.IsDotnetAvailableAsync().ConfigureAwait(false))
            throw new InvalidOperationException(
                "The 'dotnet' CLI is not available. Please install the .NET SDK."
            );
        if (output.Exists && !force)
            throw new InvalidOperationException(
                $"Output directory already exists: {output.FullName}. Use --force to overwrite."
            );
        var contract = await ReadContractAsync(schema, type).ConfigureAwait(false);
        await stdout
            .WriteLineAsync(
                $"Read {contract.Fields.Count} root fields from the contract schema {contract.FileName}."
            )
            .ConfigureAwait(false);
        await (generator ?? new TraxProjectGenerator())
            .GenerateContractAsync(contract, output.FullName, name, force, path)
            .ConfigureAwait(false);
        await WriteNextStepsAsync(output, name, stdout).ConfigureAwait(false);
        var writer = new ContractWriter(contract, name, path);
        await stdout
            .WriteLineAsync(
                $"  # The hub serves {contract.FileName} at {writer.ServedPath}; "
                    + $"{name}.Hub/{writer.RegistrationFile} maps each field to its train."
            )
            .ConfigureAwait(false);
        return 0;
    }

    private static async Task<ContractSchema> ReadContractAsync(FileInfo schema, string? type)
    {
        if (!schema.Exists)
            throw new InvalidOperationException($"Schema file not found: {schema.FullName}");
        string detected;
        try
        {
            detected = SchemaDetector.Detect(schema.FullName, type);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        if (!string.Equals(detected, "graphql", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "--contract serves a GraphQL schema file; an OpenAPI document cannot be one."
            );
        return await ContractSchema.ReadAsync(schema.FullName).ConfigureAwait(false);
    }

    private static int Fail()
    {
        Environment.ExitCode = 1;
        return 1;
    }
}

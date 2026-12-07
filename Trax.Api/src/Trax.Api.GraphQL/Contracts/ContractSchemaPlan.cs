using HotChocolate.Language;
using Trax.Api.GraphQL.Configuration;
using Trax.Core.Extensions;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// A contract schema checked against the trains that answer it: the file, the plan for each root
/// field, and what the schema is served under. Built by <c>AddTraxGraphQL</c>, which refuses the
/// host when <see cref="Check"/> finds anything, naming every problem at once.
/// </summary>
internal sealed class ContractSchemaPlan
{
    private ContractSchemaPlan(
        ContractSchemaBuilder builder,
        ContractDocument document,
        IReadOnlyList<ContractFieldPlan> fields
    )
    {
        Builder = builder;
        Document = document;
        Fields = fields;
    }

    public ContractSchemaBuilder Builder { get; }

    public string Name => Builder.Name;

    public ContractDocument Document { get; }

    public IReadOnlyList<ContractFieldPlan> Fields { get; }

    /// <summary>
    /// Checks <paramref name="builder"/>'s file against its mappings and the registered trains,
    /// and returns the plan, or throws naming every problem.
    /// </summary>
    public static ContractSchemaPlan Check(
        ContractSchemaBuilder builder,
        IReadOnlyList<TrainRegistration> trains
    )
    {
        var problems = new List<string>();
        if (builder.Document is null)
            throw new InvalidOperationException(
                $"The contract schema '{builder.Name}' has no document: call FromFile, "
                    + "FromEmbeddedResource or FromString."
            );
        if (builder.Path is null)
            throw new InvalidOperationException(
                $"The contract schema '{builder.Name}' has no path: call At(\"/{builder.Name}/graphql\")."
            );

        var document = ContractDocument.Parse(builder.Name, builder.Document);
        var fit = new ContractTypeFit(document);
        var plans = new List<ContractFieldPlan>();
        var declared = document.RootFields().ToList();
        Unserved(builder, document, declared, problems);

        foreach (var (typeName, field) in declared)
        {
            var coordinate = typeName + "." + field.Name.Value;
            var mapped = builder.Fields.FirstOrDefault(f =>
                string.Equals(f.Coordinate, coordinate, StringComparison.Ordinal)
            );
            if (mapped is null)
            {
                problems.Add(
                    $"{coordinate} has no train: map it with .Field(\"{coordinate}\", f => f.Train<...>())."
                );
                continue;
            }

            var isSubscription = string.Equals(
                typeName,
                document.SubscriptionType,
                StringComparison.Ordinal
            );
            if (
                PlanField(
                    builder,
                    document,
                    fit,
                    trains,
                    coordinate,
                    field,
                    mapped,
                    isSubscription,
                    problems
                ) is
                { } plan
            )
                plans.Add(plan);
        }

        problems.AddRange(fit.Problems);
        Refuse(builder, problems);

        return new ContractSchemaPlan(builder, document, plans);
    }

    private static void Refuse(ContractSchemaBuilder builder, List<string> problems)
    {
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"The contract schema '{builder.Name}' ({builder.DocumentSource}) cannot be served as written:"
                    + Environment.NewLine
                    + string.Join(
                        Environment.NewLine,
                        problems.Distinct(StringComparer.Ordinal).Select(p => "  - " + p)
                    )
            );
    }

    /// <summary>What the file declares that cannot be served, and mappings for no declared field.</summary>
    private static void Unserved(
        ContractSchemaBuilder builder,
        ContractDocument document,
        List<(string Type, FieldDefinitionNode Field)> declared,
        List<string> problems
    )
    {
        foreach (var unsupported in document.Unsupported)
            problems.Add(
                $"The file declares '{FirstLine(unsupported)}': a contract schema serves object, "
                    + "input and enum types and the built-in scalars, not interfaces, unions, custom "
                    + "scalars or extensions."
            );
        foreach (var mapped in builder.Fields)
            if (!declared.Exists(d => Is(d, mapped.Coordinate)))
                problems.Add(
                    $"{mapped.Coordinate} is mapped, but the file declares no such root field."
                );
    }

    /// <summary>The train a field's mapping names for its kind of field, or null after saying why.</summary>
    private static Type? TrainTypeOf(
        string coordinate,
        ContractField mapped,
        bool isSubscription,
        List<string> problems
    )
    {
        if (isSubscription && mapped.Train is not null)
            problems.Add(
                $"{coordinate} is a subscription: name its topic train with .Topic<...>(), not .Train<...>()."
            );
        if (!isSubscription && (mapped.Topic is not null || mapped.AnswerWith is not null))
            problems.Add($"{coordinate} is not a subscription: name its train with .Train<...>().");
        var trainType = isSubscription ? mapped.Topic : mapped.Train;
        if (trainType is null)
            problems.Add(
                isSubscription
                    ? $"{coordinate} has no topic train: map it with .Topic<...>()."
                    : $"{coordinate} has no train: map it with .Train<...>()."
            );
        return trainType;
    }

    /// <summary>The idempotency key's argument path, checked to be a mutation's non-null key.</summary>
    private static IReadOnlyList<string>? Idempotency(
        ContractDocument document,
        string coordinate,
        FieldDefinitionNode field,
        ContractField mapped,
        TrainRegistration train,
        List<string> problems
    )
    {
        if (mapped.IdempotencyPath is null)
            return null;
        if (train.HasAllowAnonymousAttribute)
            problems.Add(
                $"{coordinate} is idempotent, but its train {train.ServiceType.FullName} is "
                    + "[TraxAllowAnonymous]: an answer is kept per caller's principal id, which a "
                    + "caller who is not signed in does not have. Mark the train [TraxAuthorize], "
                    + "or drop .Idempotent(...)."
            );
        if (
            !string.Equals(
                DeclaringType(coordinate),
                document.MutationType,
                StringComparison.Ordinal
            )
        )
            problems.Add($"{coordinate} is not a mutation; only a mutation is made idempotent.");
        var path = mapped.IdempotencyPath.Split('.');
        if (!KeyIsDeclared(document, field.Arguments, path))
            problems.Add(
                $"{coordinate}'s idempotency key '{mapped.IdempotencyPath}' is not a non-null ID or String among its arguments."
            );
        else if (NullableStep(field.Arguments, document, path) is { } nullable)
            problems.Add(
                $"{coordinate}'s idempotency key '{mapped.IdempotencyPath}' is reached through "
                    + $"'{nullable}', which may be null: every argument on the key's path must be non-null."
            );
        return path;
    }

    private static ContractFieldPlan? PlanField(
        ContractSchemaBuilder builder,
        ContractDocument document,
        ContractTypeFit fit,
        IReadOnlyList<TrainRegistration> trains,
        string coordinate,
        FieldDefinitionNode field,
        ContractField mapped,
        bool isSubscription,
        List<string> problems
    )
    {
        if (TrainTypeOf(coordinate, mapped, isSubscription, problems) is not { } trainType)
            return null;

        if (Registration(trains, trainType, coordinate, problems) is not { } train)
            return null;
        Posture(builder, train, coordinate, problems);

        var unwrap = UnwrappedInput(document, field);
        if (unwrap is not null)
            fit.Input(
                coordinate + "(input)",
                field.Arguments[0].Type,
                train.InputType,
                nullability: null
            );
        else
            fit.Arguments(coordinate, field.Arguments, train.InputType);

        var answer = isSubscription
            ? PlanSubscription(
                builder,
                fit,
                trains,
                coordinate,
                field,
                mapped,
                train,
                unwrap,
                problems
            )
            : null;
        if (!isSubscription)
            fit.Output(coordinate, field.Type, train.OutputType, nullability: null);

        var idempotency = Idempotency(document, coordinate, field, mapped, train, problems);

        return new ContractFieldPlan(
            coordinate,
            field,
            train,
            unwrap,
            idempotency,
            answer,
            isSubscription
        );
    }

    /// <summary>
    /// Checks a subscription's topic train answers a topic name, and its answering train, when it
    /// has one, fits the field; returns the answering train.
    /// </summary>
    private static TrainRegistration? PlanSubscription(
        ContractSchemaBuilder builder,
        ContractTypeFit fit,
        IReadOnlyList<TrainRegistration> trains,
        string coordinate,
        FieldDefinitionNode field,
        ContractField mapped,
        TrainRegistration topic,
        string? unwrap,
        List<string> problems
    )
    {
        if (topic.OutputType != typeof(string))
            problems.Add(
                $"{coordinate}'s topic train {topic.ServiceType.FullName} answers {topic.OutputType.FullName}; "
                    + "a topic train answers the topic's name, a string."
            );
        if (mapped.AnswerWith is null)
        {
            problems.Add(
                $"{coordinate} has no answering train: name the train that answers each event with .AnswerWith<...>()."
            );
            return null;
        }
        if (Registration(trains, mapped.AnswerWith, coordinate, problems) is not { } answering)
            return null;

        Posture(builder, answering, coordinate, problems);
        if (unwrap is not null)
            fit.Input(
                coordinate + "(input)",
                field.Arguments[0].Type,
                answering.InputType,
                nullability: null
            );
        else
            AnswerArguments(fit, coordinate, field, answering, problems);
        fit.Output(coordinate, field.Type, answering.OutputType, nullability: null);
        return answering;
    }

    /// <summary>
    /// The answering train of a subscription takes the arguments it names; the subscription may
    /// carry more (a participant the topic train checks), so only its own members must be there.
    /// </summary>
    private static void AnswerArguments(
        ContractTypeFit fit,
        string coordinate,
        FieldDefinitionNode field,
        TrainRegistration answering,
        List<string> problems
    )
    {
        var members = answering
            .InputType.GetProperties(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
            )
            .Where(p => p.SetMethod is { IsPublic: true })
            .ToList();
        var named = field
            .Arguments.Where(a =>
                members.Exists(m =>
                    string.Equals(ContractJson.NameOf(m), a.Name.Value, StringComparison.Ordinal)
                )
            )
            .ToList();
        foreach (var member in members)
            if (
                !named.Exists(a =>
                    string.Equals(
                        ContractJson.NameOf(member),
                        a.Name.Value,
                        StringComparison.Ordinal
                    )
                )
            )
                problems.Add(
                    $"{answering.InputType.FullName}.{member.Name} has no argument on {coordinate}, so it would never be sent."
                );
        fit.Arguments(coordinate, named, answering.InputType);
    }

    private static string DeclaringType(string coordinate) =>
        coordinate[..coordinate.IndexOf('.', StringComparison.Ordinal)];

    private static TrainRegistration? Registration(
        IReadOnlyList<TrainRegistration> trains,
        Type trainType,
        string coordinate,
        List<string> problems
    )
    {
        var found = trains.FirstOrDefault(t => t.ServiceType == trainType);
        if (found is null)
            problems.Add(
                $"{coordinate} names {trainType.FullName}, which is not a registered train: register it "
                    + "with AddMediator(...) before AddTraxGraphQL."
            );
        return found;
    }

    private static void Posture(
        ContractSchemaBuilder builder,
        TrainRegistration train,
        string coordinate,
        List<string> problems
    )
    {
        var violation = ExposureAuthorizationRule.Evaluate(
            hasAuthorize: train.HasAuthorizeAttribute,
            hasAllowAnonymous: train.HasAllowAnonymousAttribute,
            endpointGated: builder.AuthorizationRequired
        );
        if (violation != ExposureViolation.None)
            problems.Add(
                coordinate
                    + ": "
                    + ExposureAuthorizationRule.BuildMessage(
                        "contract-schema train",
                        train.ServiceType.FullName ?? train.ServiceType.Name,
                        violation
                    )
            );
    }

    /// <summary>The argument named <c>input</c>, when it is the field's only one and an input object.</summary>
    private static string? UnwrappedInput(ContractDocument document, FieldDefinitionNode field) =>
        field.Arguments is [var only]
        && string.Equals(only.Name.Value, "input", StringComparison.Ordinal)
        && document.InputObject(only.Type.NamedType().Name.Value) is not null
            ? "input"
            : null;

    private static bool KeyIsDeclared(
        ContractDocument document,
        IReadOnlyList<InputValueDefinitionNode> arguments,
        IReadOnlyList<string> path
    )
    {
        IReadOnlyList<InputValueDefinitionNode> level = arguments;
        for (var i = 0; i < path.Count; i++)
        {
            var value = level.FirstOrDefault(a =>
                string.Equals(a.Name.Value, path[i], StringComparison.Ordinal)
            );
            if (value is null)
                return false;
            if (i == path.Count - 1)
                return value.Type
                    is NonNullTypeNode { Type: NamedTypeNode { Name.Value: "ID" or "String" } };
            if (document.InputObject(value.Type.NamedType().Name.Value) is not { } next)
                return false;
            level = next.Fields;
        }
        return false;
    }

    /// <summary>
    /// The first argument before the last on a declared key's <paramref name="path"/> that may be
    /// null, or null when every one is non-null.
    /// </summary>
    private static string? NullableStep(
        IReadOnlyList<InputValueDefinitionNode> arguments,
        ContractDocument document,
        IReadOnlyList<string> path
    )
    {
        IReadOnlyList<InputValueDefinitionNode> level = arguments;
        for (var i = 0; i < path.Count - 1; i++)
        {
            var value = level.First(a =>
                string.Equals(a.Name.Value, path[i], StringComparison.Ordinal)
            );
            if (value.Type is not NonNullTypeNode)
                return string.Join('.', path.Take(i + 1));
            level = document.InputObject(value.Type.NamedType().Name.Value).NotNull().Fields;
        }
        return null;
    }

    private static bool Is((string Type, FieldDefinitionNode Field) declared, string coordinate) =>
        string.Equals(
            declared.Type + "." + declared.Field.Name.Value,
            coordinate,
            StringComparison.Ordinal
        );

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();
}

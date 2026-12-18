using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Trax.Effect.Generators;

/// <summary>
/// The interface to write for one partial train: where it goes, what it is called and the
/// <c>IServiceTrain</c> it extends. Equal when its text would be, so the generator writes again
/// only when it changes.
/// </summary>
internal sealed class TrainInterface : IEquatable<TrainInterface>
{
    private const string ServiceTrainNamespace = "Trax.Effect.Services.ServiceTrain";

    private static readonly SymbolDisplayFormat TypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    private TrainInterface(string? ns, string train, bool isPublic, string input, string output)
    {
        Namespace = ns;
        Train = train;
        IsPublic = isPublic;
        Input = input;
        Output = output;
    }

    /// <summary>The train's namespace, or null for the global one.</summary>
    public string? Namespace { get; }

    /// <summary>The train class's name.</summary>
    public string Train { get; }

    /// <summary>Whether the train, and so its interface, is public rather than internal.</summary>
    public bool IsPublic { get; }

    /// <summary>The train's input type, fully qualified.</summary>
    public string Input { get; }

    /// <summary>The train's output type, fully qualified.</summary>
    public string Output { get; }

    /// <summary>The interface's name: <c>I</c> and the train's.</summary>
    public string Name => "I" + Train;

    /// <summary>The name of the file it is written to, unique in the compilation.</summary>
    public string HintName => (Namespace is null ? "" : Namespace + ".") + Name + ".g.cs";

    /// <summary>
    /// The interface <paramref name="symbol"/> needs, or null when it needs none: it is not a
    /// concrete, non-generic, top-level train, or it already implements a train interface of its
    /// own, or its namespace already declares a type of the interface's name.
    /// </summary>
    public static TrainInterface? Of(INamedTypeSymbol? symbol)
    {
        if (
            symbol is not { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false }
            || symbol.TypeParameters.Length > 0
            || symbol.ContainingType is not null
        )
            return null;

        var serviceTrain = ServiceTrainBase(symbol);

        if (serviceTrain is null || HasTrainInterface(symbol))
            return null;

        if (symbol.ContainingNamespace.GetTypeMembers("I" + symbol.Name).Length > 0)
            return null;

        return new TrainInterface(
            symbol.ContainingNamespace.IsGlobalNamespace
                ? null
                : symbol.ContainingNamespace.ToDisplayString(),
            symbol.Name,
            symbol.DeclaredAccessibility == Accessibility.Public,
            serviceTrain.TypeArguments[0].ToDisplayString(TypeFormat),
            serviceTrain.TypeArguments[1].ToDisplayString(TypeFormat)
        );
    }

    private static INamedTypeSymbol? ServiceTrainBase(INamedTypeSymbol symbol)
    {
        for (var type = symbol.BaseType; type is not null; type = type.BaseType)
        {
            if (
                string.Equals(type.MetadataName, "ServiceTrain`2", StringComparison.Ordinal)
                && string.Equals(
                    type.ContainingNamespace.ToDisplayString(),
                    ServiceTrainNamespace,
                    StringComparison.Ordinal
                )
            )
                return type;
        }

        return null;
    }

    private static bool HasTrainInterface(INamedTypeSymbol symbol) =>
        symbol.AllInterfaces.Any(i =>
            !i.IsGenericType && i.AllInterfaces.Any(IsServiceTrainInterface)
        );

    private static bool IsServiceTrainInterface(INamedTypeSymbol type) =>
        string.Equals(type.MetadataName, "IServiceTrain`2", StringComparison.Ordinal)
        && string.Equals(
            type.ContainingNamespace.ToDisplayString(),
            ServiceTrainNamespace,
            StringComparison.Ordinal
        );

    /// <inheritdoc />
    public bool Equals(TrainInterface? other) =>
        other is not null
        && string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
        && string.Equals(Train, other.Train, StringComparison.Ordinal)
        && IsPublic == other.IsPublic
        && string.Equals(Input, other.Input, StringComparison.Ordinal)
        && string.Equals(Output, other.Output, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as TrainInterface);

    /// <inheritdoc />
    public override int GetHashCode() =>
        StringComparer.Ordinal.GetHashCode(HintName)
        ^ StringComparer.Ordinal.GetHashCode(Input + "," + Output);
}

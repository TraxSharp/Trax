using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Trax.Effect.Generators;

/// <summary>
/// Refuses an inline step, <c>Chain("Name", lambda)</c>, whose lambda captures a local, a
/// parameter or the train, or that is an instance method: a chain is a declaration, read once
/// and run many times, so a step reads only its own parameters. The same step is refused when the
/// chain is read; this says so at the line, before the host starts.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InlineStepCaptureAnalyzer : DiagnosticAnalyzer
{
    /// <summary>TRAX001: an inline step captures state.</summary>
    public static readonly DiagnosticDescriptor CapturesState = new(
        id: "TRAX001",
        title: "An inline step captures state",
        messageFormat: "The inline step '{0}' captures '{1}'. Take it as a parameter, from Memory "
            + "or the container, or make the step static.",
        category: "Trax.Trains",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A chain is read once and run many times, so an inline step reads only "
            + "what it is handed.",
        helpLinkUri: "https://traxsharp.net/docs/sdk-reference/train-methods/chain#inline-steps"
    );

    private static readonly string[] ChainTypes = new[]
    {
        "Trax.Core.Train.Train`2",
        "Trax.Core.Train.MonadTask`2",
        "Trax.Core.Monad.Monad`2",
    };

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(CapturesState);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Analyze, OperationKind.Invocation);
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;

        if (!IsInlineChain(invocation.TargetMethod) || invocation.Arguments.Length != 2)
            return;

        var name = invocation.Arguments[0].Value.ConstantValue.Value as string ?? "?";
        var step = invocation.Arguments[1].Value;

        while (step is IConversionOperation conversion)
            step = conversion.Operand;

        if (step is not IDelegateCreationOperation creation)
            return;

        var captured = creation.Target switch
        {
            IAnonymousFunctionOperation lambda => Captured(lambda, context),
            IMethodReferenceOperation { Method.IsStatic: false } method => method.Method.Name,
            _ => null,
        };

        if (captured is not null)
            context.ReportDiagnostic(
                Diagnostic.Create(CapturesState, creation.Syntax.GetLocation(), name, captured)
            );
    }

    private static bool IsInlineChain(IMethodSymbol method) =>
        string.Equals(method.Name, "Chain", StringComparison.Ordinal)
        && method.Parameters.Length == 2
        && method.Parameters[0].Type.SpecialType == SpecialType.System_String
        && string.Equals(
            method.Parameters[1].Type.ToDisplayString(),
            "System.Delegate",
            StringComparison.Ordinal
        )
        && method.ContainingType is { } type
        && ChainTypes.Contains(
            type.OriginalDefinition.ContainingNamespace.ToDisplayString()
                + "."
                + type.OriginalDefinition.MetadataName,
            StringComparer.Ordinal
        );

    /// <summary>
    /// The name of the first thing <paramref name="lambda"/> captures, or null when it captures
    /// nothing: a variable from outside it, or the instance it was written in.
    /// </summary>
    private static string? Captured(
        IAnonymousFunctionOperation lambda,
        OperationAnalysisContext context
    )
    {
        context.CancellationToken.ThrowIfCancellationRequested();

        if (lambda.Symbol.IsStatic)
            return null;

        foreach (var operation in lambda.Body.Descendants())
        {
            if (
                operation is IInstanceReferenceOperation
                {
                    ReferenceKind: InstanceReferenceKind.ContainingTypeInstance,
                }
            )
                return "this";

            var symbol = operation switch
            {
                ILocalReferenceOperation local => (ISymbol)local.Local,
                IParameterReferenceOperation parameter => parameter.Parameter,
                _ => null,
            };

            if (symbol is not null && IsOutside(symbol, lambda.Symbol))
                return symbol.Name;
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="symbol"/>, a local or a parameter, belongs to something other than
    /// <paramref name="lambda"/> or a function nested in it.
    /// </summary>
    private static bool IsOutside(ISymbol symbol, IMethodSymbol lambda)
    {
        for (var owner = symbol.ContainingSymbol; owner is not null; owner = owner.ContainingSymbol)
        {
            if (SymbolEqualityComparer.Default.Equals(owner, lambda))
                return false;

            if (
                owner
                is not IMethodSymbol
                {
                    MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction,
                }
            )
                return true;
        }

        return true;
    }
}

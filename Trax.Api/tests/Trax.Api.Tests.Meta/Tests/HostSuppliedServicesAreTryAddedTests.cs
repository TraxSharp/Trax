using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// A default Trax registers for a service the host is documented to supply itself goes in with
/// <c>TryAdd</c>, so a host that registered its own first keeps it. Registered with
/// <c>Add</c> or <c>Replace</c>, the default is the one resolved and the host's is dropped
/// without a word, as <c>AddMediator</c>'s principal provider once dropped a host's and with it
/// the per-principal run cap. Every <c>Add</c> or <c>Replace</c> of such a service in
/// <c>src</c> is either listed here, with why it overwrites on purpose, or refused.
///
/// <para>Not ADR-enforcing: it holds new code to what the registration docs already promise
/// (a host's own service is kept whichever order it is registered in), a tripwire for a bug
/// that shipped once, not a choice between designs.</para>
/// </summary>
/// <remarks>
/// The scan is syntactic: it reads <c>AddSingleton&lt;T&gt;</c>, <c>AddScoped&lt;T&gt;</c>,
/// <c>AddTransient&lt;T&gt;</c>, <c>Add</c> or <c>Replace</c> of a
/// <c>ServiceDescriptor.Singleton&lt;T&gt;</c> (and Scoped, Transient), and
/// <c>AddSingleton(TimeProvider.System)</c>. Keyed registrations replace nothing and are not read.
/// </remarks>
[TestFixture]
public class HostSuppliedServicesAreTryAddedTests
{
    /// <summary>
    /// The services a host is documented to supply itself, by simple type name, with where that
    /// is documented.
    /// </summary>
    private static readonly Dictionary<string, string> HostSupplied = new(StringComparer.Ordinal)
    {
        ["TimeProvider"] =
            "a clock of the host's own, such as a test clock (Trax.Docs/migration-guides/paging-and-collection-types.md)",
        ["ITrainAuthorizationService"] =
            "Trax.Docs/reference/registration-order.md, What order does not matter",
        ["ITraxHealthService"] =
            "Trax.Docs/reference/registration-order.md, What order does not matter",
        ["ISnapshotPrincipal"] = "Trax.Docs/statemachine/serve-features-from-the-hub-template.md",
        ["ITraxAuditRedactor"] = "Trax.Docs/sdk-reference/api-audit/add-audit.md",
        ["IContractIdempotencyStore"] =
            "Trax.Docs/sdk-reference/graphql-api/add-contract-schema.md",
        ["ICurrentPrincipalProvider"] =
            "Trax.Docs/sdk-reference/mediator-api/i-current-principal-provider.md",
    };

    /// <summary>
    /// The registrations allowed to overwrite one, as <c>file::Type.Method::Service</c>, with why.
    /// </summary>
    private static readonly Dictionary<string, string> Overwrites = new(StringComparer.Ordinal)
    {
        [
            "src/Trax.Api/Extensions/ApiServiceExtensions.cs::ApiServiceExtensions.AddTraxApi::ICurrentPrincipalProvider"
        ] =
            "replaces the mediator's null default with the request's caller, as Trax.Docs/sdk-reference/mediator-api/i-current-principal-provider.md documents, so the per-principal cap applies to HTTP runs",
    };

    [Test]
    public async Task A_host_supplied_service_is_registered_with_TryAdd()
    {
        var sites = await ScanAsync().ConfigureAwait(false);

        sites
            .Except(Overwrites.Keys, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                "a default registered with Add or Replace overwrites the service a host registered "
                    + "first; register the default with TryAdd, or list the site here with why it "
                    + "overwrites on purpose"
            );
        Overwrites
            .Keys.Except(sites, StringComparer.Ordinal)
            .Should()
            .BeEmpty("a stale entry would let a new registration of that name in unseen");
    }

    private static async Task<HashSet<string>> ScanAsync()
    {
        var sites = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            var root = await CSharpSyntaxTree
                .ParseText(await File.ReadAllTextAsync(file).ConfigureAwait(false))
                .GetRootAsync()
                .ConfigureAwait(false);
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                if (Registered(call) is { } service && HostSupplied.ContainsKey(service))
                    sites.Add($"{rel}::{ContainingMember(call)}::{service}");
        }
        return sites;
    }

    /// <summary>The simple name of the service an overwriting registration registers, if any.</summary>
    private static string? Registered(InvocationExpressionSyntax call)
    {
        var name = call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            SimpleNameSyntax simple => simple,
            _ => null,
        };
        var arguments = call.ArgumentList.Arguments;
        return name switch
        {
            GenericNameSyntax
            {
                Identifier.ValueText: "AddSingleton" or "AddScoped" or "AddTransient",
            } generic => SimpleName(generic.TypeArgumentList.Arguments[0]),
            IdentifierNameSyntax { Identifier.ValueText: "AddSingleton" }
                when arguments is [{ Expression: var only }] && IsSystemClock(only) =>
                "TimeProvider",
            IdentifierNameSyntax { Identifier.ValueText: "Add" or "Replace" }
                when arguments is [{ Expression: InvocationExpressionSyntax descriptor }] =>
                DescribedService(descriptor),
            _ => null,
        };
    }

    private static string? DescribedService(InvocationExpressionSyntax descriptor) =>
        descriptor.Expression
            is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "ServiceDescriptor" },
                Name: GenericNameSyntax
                {
                    Identifier.ValueText: "Singleton" or "Scoped" or "Transient",
                } generic,
            }
            ? SimpleName(generic.TypeArgumentList.Arguments[0])
            : null;

    private static bool IsSystemClock(ExpressionSyntax value) =>
        value
            is MemberAccessExpressionSyntax
            {
                Name.Identifier.ValueText: "System",
                Expression: SimpleNameSyntax { Identifier.ValueText: "TimeProvider" },
            };

    private static string SimpleName(TypeSyntax type) =>
        type switch
        {
            QualifiedNameSyntax qualified => SimpleName(qualified.Right),
            GenericNameSyntax generic => generic.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => type.ToString(),
        };

    private static string ContainingMember(SyntaxNode node)
    {
        var type = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
        var member = node.Ancestors()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m =>
                m
                    is MethodDeclarationSyntax
                        or ConstructorDeclarationSyntax
                        or PropertyDeclarationSyntax
            );
        var name = member switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            ConstructorDeclarationSyntax => ".ctor",
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            _ => "<field or other>",
        };
        return $"{type?.Identifier.ValueText}.{name}";
    }
}

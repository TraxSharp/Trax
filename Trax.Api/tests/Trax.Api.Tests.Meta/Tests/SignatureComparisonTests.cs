using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// A file that computes an HMAC (<c>IncrementalHash.CreateHMAC</c>, or an <c>HMACSHA*</c> type's
/// <c>HashData</c> or constructor) compares it with <c>CryptographicOperations.FixedTimeEquals</c>.
/// A signature compared with <c>==</c>, <c>SequenceEqual</c> or a string comparison returns sooner
/// the earlier it differs, which tells a caller how much of a forged signature was right. The scan
/// covers this folder's <c>src</c> and every folder upstream of it, since their signed messages
/// and requests (broadcasts, runner requests, the sandbox channel) are verified on a host this
/// folder serves.
/// </summary>
/// <remarks>
/// <para>Not ADR-enforcing: constant-time comparison is how any MAC is checked, not a choice Trax
/// made between options; the signing schemes it protects are recorded in their own folders'
/// ADRs.</para>
/// </remarks>
[TestFixture]
public class SignatureComparisonTests
{
    private static readonly string[] Folders =
    [
        "Trax.Core",
        "Trax.Effect",
        "Trax.StateMachine/dotnet",
        "Trax.Mediator",
        "Trax.Scheduler",
        "Trax.Api",
    ];

    /// <summary>Files that compute an HMAC and verify nothing a caller sent, each with its reason.</summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal)
    {
        // Hashes a decision's state so a replay can tell whether it changed. The key keeps the
        // digest from being forged into a stored record; the comparison is between two digests
        // Trax computed, and nothing secret is learnt from how long it takes.
        "Trax.Core/src/Trax.Core/Decisions/StateDigest.cs",
    };

    [Test]
    public void Every_file_that_computes_an_hmac_compares_in_constant_time()
    {
        var checkedFiles = 0;
        var offenders = new List<string>();
        foreach (var folder in Folders)
        {
            var src = MonorepoRoot.Combine(folder.Split('/').Append("src").ToArray());
            Directory.Exists(src).Should().BeTrue($"{folder}/src is scanned");
            foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(MonorepoRoot.Path, file).Replace('\\', '/');
                if (
                    rel.Contains("/obj/", StringComparison.Ordinal)
                    || rel.Contains("/bin/", StringComparison.Ordinal)
                    || Exempt.Contains(rel)
                )
                    continue;
                var verdict = Check(File.ReadAllText(file));
                if (verdict is Verdict.NoHmac)
                    continue;
                checkedFiles++;
                if (verdict is Verdict.NotConstantTime)
                    offenders.Add(rel);
            }
        }

        checkedFiles
            .Should()
            .BePositive("the signing classes compute HMACs, so the scan sees them");
        offenders
            .Should()
            .BeEmpty(
                "a signature check compares with CryptographicOperations.FixedTimeEquals. A file "
                    + "that only signs and verifies nothing goes in Exempt with its reason"
            );
    }

    [TestCase(
        "class C { bool V(byte[] k, byte[] d, byte[] s) => HMACSHA256.HashData(k, d).SequenceEqual(s); }"
    )]
    [TestCase(
        "class C { bool V(byte[] k, byte[] s) { using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, k); return Convert.ToHexString(h.GetHashAndReset()) == Convert.ToHexString(s); } }"
    )]
    [TestCase(
        "class C { bool V(byte[] k, byte[] s) { using var h = new HMACSHA512(k); return h.Hash == s; } }"
    )]
    public void A_signature_compared_by_value_is_refused(string source) =>
        Check(source).Should().Be(Verdict.NotConstantTime);

    [Test]
    public void A_signature_compared_in_constant_time_passes() =>
        Check(
                "class C { bool V(byte[] k, byte[] d, byte[] s) => CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(k, d), s); }"
            )
            .Should()
            .Be(Verdict.ConstantTime);

    private static Verdict Check(string source)
    {
        var nodes = CSharpSyntaxTree
            .ParseText(source)
            .GetCompilationUnitRoot()
            .DescendantNodes()
            .ToList();

        var computes =
            nodes
                .OfType<InvocationExpressionSyntax>()
                .Any(i =>
                    i.Expression is MemberAccessExpressionSyntax m
                    && (
                        m.Name.Identifier.Text is "CreateHMAC"
                        || (
                            m.Name.Identifier.Text is "HashData" or "HashDataAsync"
                            && IsHmacType(m.Expression)
                        )
                    )
                ) || nodes.OfType<ObjectCreationExpressionSyntax>().Any(o => IsHmacType(o.Type));
        if (!computes)
            return Verdict.NoHmac;

        var constantTime = nodes
            .OfType<InvocationExpressionSyntax>()
            .Any(i =>
                i.Expression
                    is MemberAccessExpressionSyntax { Name.Identifier.Text: "FixedTimeEquals" }
            );
        return constantTime ? Verdict.ConstantTime : Verdict.NotConstantTime;
    }

    private static bool IsHmacType(ExpressionSyntax type) =>
        type switch
        {
            IdentifierNameSyntax id => id.Identifier.Text.StartsWith(
                "HMACSHA",
                StringComparison.Ordinal
            ),
            QualifiedNameSyntax q => q.Right.Identifier.Text.StartsWith(
                "HMACSHA",
                StringComparison.Ordinal
            ),
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text.StartsWith(
                "HMACSHA",
                StringComparison.Ordinal
            ),
            _ => false,
        };

    /// <summary>What a file does with an HMAC.</summary>
    private enum Verdict
    {
        /// <summary>It computes none.</summary>
        NoHmac,

        /// <summary>It computes one and compares with <c>FixedTimeEquals</c>.</summary>
        ConstantTime,

        /// <summary>It computes one and never compares in constant time.</summary>
        NotConstantTime,
    }
}

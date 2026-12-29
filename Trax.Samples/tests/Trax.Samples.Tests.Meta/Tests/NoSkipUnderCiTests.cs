using Trax.Core.Testing;
using Trax.Core.Testing.Guards;

namespace Trax.Samples.Tests.Meta.Tests;

/// <summary>
/// A runtime skip that also skips under CI hides the day CI's copy of a service moves: the suite
/// reports skipped, the job stays green, and the code it was meant to check goes unchecked. The
/// check is the shipped <see cref="HygieneGuards.NoSkipUnderCi"/>: the method that skips reads the
/// <c>CI</c> environment variable and fails before it, or the skip says in a
/// <c>ci-skip-allowed:</c> comment why skipping under CI hides nothing.
///
/// <para>Enforces <c>Trax.Docs/adr/0005-a-skipped-test-is-a-runtime-decision.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0005-a-skipped-test-is-a-runtime-decision.md")]
[TestFixture]
public class NoSkipUnderCiTests
{
    [Test]
    public void TestSources_FailUnderCi_InsteadOfSkipping() => AssertClean(RepoRoot.Path);

    [Test]
    public async Task Guard_fails_on_a_skip_that_never_reads_CI()
    {
        using var repo = await new SyntheticRepo()
            .WriteAsync(
                "tests/Sample/SampleTests.cs",
                "public class SampleTests {\n"
                    + "    public void T() {\n"
                    + "        if (!reachable)\n"
                    + "            Assert.Ignore(\"RabbitMQ not reachable.\");\n"
                    + "    }\n"
                    + "}"
            )
            .ConfigureAwait(false);

        var act = () => AssertClean(repo.Root);

        act.Should().Throw<AssertionException>().WithMessage("*SampleTests.cs:4*");
    }

    [Test]
    public void Guard_fails_when_it_finds_no_test_source()
    {
        using var repo = new SyntheticRepo();

        var act = () => AssertClean(repo.Root);

        act.Should().Throw<AssertionException>().WithMessage("*inspected no*");
    }

    private static void AssertClean(string root)
    {
        var result = HygieneGuards.NoSkipUnderCi(
            new ArchitectureGuardOptions { RepoRootOverride = root, TestScanRoots = TestRoots.All }
        );

        result
            .Inspected.Should()
            .BeGreaterThan(
                0,
                "the guard inspected no test sources under tests/, so it checked nothing"
            );
        result
            .Offenders.Should()
            .BeEmpty(
                "Trax.Docs/adr/0005-a-skipped-test-is-a-runtime-decision.md: where CI provides what "
                    + "a test needs, the test fails under CI instead of skipping. "
                    + result.FailureMessage
            );
    }
}

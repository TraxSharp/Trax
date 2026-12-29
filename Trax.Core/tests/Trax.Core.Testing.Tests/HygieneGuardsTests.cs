using Trax.Core.Testing;
using Trax.Core.Testing.Guards;

namespace Trax.Core.Testing.Tests;

[TestFixture]
public class HygieneGuardsTests
{
    private static ArchitectureGuardOptions OptionsFor(TempRepo repo) =>
        new() { RepoRootOverride = repo.Root, TestScanRoots = ["tests"] };

    #region NoIgnoreAttribute

    [Test]
    public void NoIgnoreAttribute_FlagsIgnoredTest()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { [Test, Ignore(\"x\")] public void A() {} }"
        );

        var result = HygieneGuards.NoIgnoreAttribute(OptionsFor(repo));

        result.Passed.Should().BeFalse();
        result.Offenders.Should().ContainSingle(o => o.Contains("tests/Sample/FooTests.cs"));
        result.Inspected.Should().Be(1);
    }

    [TestCase("[TestCase(1, Ignore = \"x\")]")]
    [TestCase("[TestCase(1, IgnoreReason = \"x\")]")]
    [TestCase("[NUnit.Framework.Ignore(\"x\")]")]
    [TestCase("[IgnoreAttribute(\"x\")]")]
    [TestCase("[Test,\n Ignore(\"x\")]")]
    public void NoIgnoreAttribute_FlagsEveryDeclarationTimeSkip(string attribute)
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { " + attribute + " public void A(int n) {} }"
        );

        HygieneGuards
            .NoIgnoreAttribute(OptionsFor(repo))
            .Passed.Should()
            .BeFalse($"{attribute} skips the test at declaration time, which ADR 0005 rejects");
    }

    [Test]
    public void NoIgnoreAttribute_IgnoresCommentedOccurrence()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { /* [Ignore] in a comment */ public void A() {} }"
        );

        HygieneGuards.NoIgnoreAttribute(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    [Test]
    public void NoIgnoreAttribute_RespectsAllowlist()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { [Ignore(\"gated\")] public void A() {} }"
        );

        var options = OptionsFor(repo) with
        {
            NoIgnoreKnownExceptions = new HashSet<string>(StringComparer.Ordinal)
            {
                "tests/Sample/FooTests.cs",
            },
        };

        HygieneGuards.NoIgnoreAttribute(options).Passed.Should().BeTrue();
    }

    #endregion

    #region NoLegacyAsserts

    [Test]
    public void NoLegacyAsserts_FlagsClassicAssert()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { public void A() { Assert.AreEqual(1, 1); } }"
        );

        var result = HygieneGuards.NoLegacyAsserts(OptionsFor(repo));

        result.Passed.Should().BeFalse();
        result.Offenders.Should().ContainSingle(o => o.Contains("Assert.AreEqual"));
    }

    [Test]
    public void NoLegacyAsserts_AllowsFluentStyle()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { public void A() { result.Should().Be(1); } }"
        );

        HygieneGuards.NoLegacyAsserts(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    #endregion

    #region NoFixedDelays

    [Test]
    public void NoFixedDelays_FlagsUnjustifiedDelay()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { public async Task A() { await Task.Delay(2000); } }"
        );

        var result = HygieneGuards.NoFixedDelays(OptionsFor(repo));

        result.Passed.Should().BeFalse();
        result.Offenders.Should().ContainSingle(o => o.Contains("Task.Delay"));
    }

    [Test]
    public void NoFixedDelays_AllowsJustifiedDelay()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests { public async Task A() {\n"
                + "    // measuring-interval: prove two stamps are 50ms apart\n"
                + "    await Task.Delay(50);\n"
                + "} }"
        );

        HygieneGuards.NoFixedDelays(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    #endregion

    #region NoUnsynchronisedAssertAfterStart

    private static string StartedThen(string between) =>
        "public class FooTests {\n"
        + "    public async Task A() {\n"
        + "        await service.StartAsync(CancellationToken.None);\n"
        + between
        + "        await train.Received(1).Run(Arg.Any<int>());\n"
        + "    }\n"
        + "}";

    [Test]
    public void NoUnsynchronisedAssertAfterStart_FlagsACheckStraightAfterTheStart()
    {
        using var repo = new TempRepo().Write("tests/Sample/FooTests.cs", StartedThen(""));

        var result = HygieneGuards.NoUnsynchronisedAssertAfterStart(OptionsFor(repo));

        result.Passed.Should().BeFalse();
        result.Offenders.Should().ContainSingle(o => o.Contains("started at line 3"));
    }

    [Test]
    public void NoUnsynchronisedAssertAfterStart_FlagsAStartThroughATestHelper()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    public async Task A() {\n"
                + "        var first = await StartAsync();\n"
                + "        await scheduler.DidNotReceive().Requeue();\n"
                + "    }\n"
                + "    private async Task<int> StartAsync() => await jobs.StartAsync();\n"
                + "}"
        );

        HygieneGuards
            .NoUnsynchronisedAssertAfterStart(OptionsFor(repo))
            .Offenders.Should()
            .ContainSingle(o => o.Contains("FooTests.cs:4"));
    }

    [TestCase("        await trainHit.Task.WaitAsync(TimeSpan.FromSeconds(10));\n")]
    [TestCase("        (await WaitUntilAsync(() => ran, Timeout)).Should().BeTrue();\n")]
    [TestCase("        await service.StopAsync(CancellationToken.None);\n")]
    [TestCase("        await cycles.WhenReached(2);\n")]
    [TestCase("        await jobs.Current;\n")]
    [TestCase("        var handler = await started;\n")]
    public void NoUnsynchronisedAssertAfterStart_AllowsACheckAfterAWait(string wait)
    {
        using var repo = new TempRepo().Write("tests/Sample/FooTests.cs", StartedThen(wait));

        HygieneGuards.NoUnsynchronisedAssertAfterStart(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    [Test]
    public void NoUnsynchronisedAssertAfterStart_AllowsAStartMarkedSynchronous()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            StartedThen("")
                .Replace(
                    "        await service.StartAsync",
                    "        // synchronous-start: the gate checks inside the awaited StartAsync.\n"
                        + "        await service.StartAsync",
                    StringComparison.Ordinal
                )
        );

        HygieneGuards.NoUnsynchronisedAssertAfterStart(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    [Test]
    public void NoUnsynchronisedAssertAfterStart_DoesNotCarryAStartIntoTheNextMethod()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    public async Task A() { await service.StartAsync(default); }\n"
                + "    public async Task B() {\n"
                + "        await train.Received(1).Run(Arg.Any<int>());\n"
                + "    }\n"
                + "}"
        );

        HygieneGuards.NoUnsynchronisedAssertAfterStart(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    #endregion

    #region NoSkipUnderCi

    [TestCase("if (!reachable)\n            Assert.Ignore(\"RabbitMQ not reachable.\");")]
    [TestCase("if (!reachable)\n            Assert.Inconclusive(\"Postgres not reachable.\");")]
    public void NoSkipUnderCi_FlagsASkipThatNeverReadsCi(string skip)
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n    public void A() {\n        " + skip + "\n    }\n}"
        );

        var result = HygieneGuards.NoSkipUnderCi(OptionsFor(repo));

        result.Passed.Should().BeFalse("the skip reports green in CI when the service is gone");
        result.Offenders.Should().ContainSingle(o => o.Contains("tests/Sample/FooTests.cs:4"));
    }

    [Test]
    public void NoSkipUnderCi_AllowsASkipInAMethodThatFailsUnderCi()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    private static void Unavailable(string why) {\n"
                + "        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(\"CI\")))\n"
                + "            Assert.Fail(why);\n"
                + "        Assert.Ignore(why);\n"
                + "    }\n"
                + "}"
        );

        HygieneGuards.NoSkipUnderCi(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    [Test]
    public void NoSkipUnderCi_DoesNotCarryACiCheckIntoTheNextMethod()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    private static bool OnCi() => Environment.GetEnvironmentVariable(\"CI\") is not null;\n"
                + "    public void A() {\n"
                + "        Assert.Ignore(\"not reachable\");\n"
                + "    }\n"
                + "}"
        );

        HygieneGuards
            .NoSkipUnderCi(OptionsFor(repo))
            .Offenders.Should()
            .ContainSingle(o => o.Contains("FooTests.cs:4"));
    }

    [Test]
    public void NoSkipUnderCi_AllowsAMarkedSkip()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    public void A() {\n"
                + "        // ci-skip-allowed: file modes are Unix-only, and CI runs Linux.\n"
                + "        if (OperatingSystem.IsWindows())\n"
                + "            Assert.Ignore(\"file modes are Unix-only\");\n"
                + "    }\n"
                + "}"
        );

        HygieneGuards.NoSkipUnderCi(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    [Test]
    public void NoSkipUnderCi_IgnoresASkipInACommentOrString()
    {
        using var repo = new TempRepo().Write(
            "tests/Sample/FooTests.cs",
            "public class FooTests {\n"
                + "    // Assert.Ignore(\"x\") is how a skip is written.\n"
                + "    private const string Hint = \"use Assert.Ignore(reason)\";\n"
                + "}"
        );

        HygieneGuards.NoSkipUnderCi(OptionsFor(repo)).Passed.Should().BeTrue();
    }

    #endregion
}

namespace Trax.Effect.Tests.Broadcaster.UnitTests;

/// <summary>
/// What a test that needs the broker does when it cannot reach one: it skips on a developer's
/// machine and fails under CI (where <c>CI</c> is set), which starts RabbitMQ for this folder. A
/// skip there would report the signing and exchange tests green without running one of them.
/// </summary>
internal static class RabbitMqPrerequisite
{
    public static void Unreachable(string uri, Exception ex)
    {
        var why = $"RabbitMQ not reachable at {uri}: {ex.Message}";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
            Assert.Fail(
                $"{why} CI starts RabbitMQ for Trax.Effect (.github/ci/packages.json), so this "
                    + "test must run there."
            );
        Assert.Ignore(why);
    }
}

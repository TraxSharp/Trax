namespace Trax.Samples.Tests.Meta.Infrastructure;

/// <summary>
/// The folders the test-hygiene guards scan: the samples' tests, and those of
/// <c>book/ShopfrontPlain</c> (the shop written without Trax, which no page prints).
/// <c>book/Shopfront</c> is left out because the book prints it and its own
/// <c>ArchitectureGuards</c> adopt the shipped fixtures. <c>book/ShopfrontRecordings</c> is left out
/// because it is a recorder run by hand: it paces the shop with timed waits so the website's
/// recordings play at reading speed, and asserts with NUnit's own <c>Assert.That</c>.
/// </summary>
internal static class TestRoots
{
    public static readonly string[] All = ["tests", "book/ShopfrontPlain/tests"];
}

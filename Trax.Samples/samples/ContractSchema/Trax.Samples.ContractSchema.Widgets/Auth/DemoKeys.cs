namespace Trax.Samples.ContractSchema.Widgets.Auth;

/// <summary>
/// Plaintext demonstration API keys for two signed-in callers, Kim and Sam. NO WARRANTY: they are
/// published in this repository and are not secrets. Program.cs registers them only in
/// Development, and the <c>do-not-use-in-production</c> marker makes Trax.Api refuse to start with
/// them anywhere else.
/// </summary>
public static class DemoKeys
{
    /// <summary>Kim's key.</summary>
    public const string KimKey = "kim-key-do-not-use-in-production";

    /// <summary>Sam's key.</summary>
    public const string SamKey = "sam-key-do-not-use-in-production";
}

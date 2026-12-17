using System.Globalization;

namespace ShopfrontPlain.Hosting;

public static class WorkerIdentity
{
    // What a claim records as its claimant: this machine and process.
    public static readonly string Current =
        Environment.MachineName
        + ":"
        + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
}

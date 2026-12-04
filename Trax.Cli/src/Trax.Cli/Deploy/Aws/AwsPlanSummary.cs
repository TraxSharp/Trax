using System.Globalization;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.Cli.Deploy.Aws;

/// <summary>
/// What <c>trax deploy plan</c> says about an environment's two templates: what each creates, and roughly what the
/// two cost idle.
/// </summary>
internal static class AwsPlanSummary
{
    // Approximate monthly prices, us-east-1 on-demand, 730 hours, October 2026. Other regions differ.
    private const decimal NatGateway = 32.85m;
    private const decimal PublicAddress = 3.65m;
    private const decimal LoadBalancer = 16.43m;
    private const decimal SmallMultiAzDatabase = 51.32m; // db.t4g.small Multi-AZ, 20 GB gp3
    private const decimal MicroDatabase = 14.00m; // db.t4g.micro single-AZ, 20 GB gp3
    private const decimal Secret = 0.40m;

    public static IEnumerable<string> Lines(
        DeployFile file,
        string environment,
        AwsTemplates templates
    )
    {
        var env = file.Environment(environment);
        var stacks = new[]
        {
            (Name: file.FoundationStackName(environment), Template: templates.Foundation),
            (Name: file.StackName(environment), Template: templates.Runtime),
        };
        foreach (var (name, template) in stacks)
        foreach (var line in ResourceLines(name, env, template))
            yield return line;

        bool Has(string id) =>
            stacks.Any(s => ((JsonObject)s.Template["Resources"].NotNull()).ContainsKey(id));
        var tasks = file.Services.Keys.Sum(s => file.Count(env, s));
        var costs = new List<(string What, decimal Monthly)>();
        if (Has("NatGateway"))
            costs.Add(("NAT gateway and its address", NatGateway + PublicAddress));
        if (Has("LoadBalancer"))
            costs.Add(("Load balancer", LoadBalancer));
        if (Has("Database"))
            costs.Add(
                string.Equals(env.Profile, DeployEnvironment.Production, StringComparison.Ordinal)
                    ? ("Database, db.t4g.small Multi-AZ", SmallMultiAzDatabase)
                    : ("Database, db.t4g.micro", MicroDatabase)
            );
        if (Has("OriginSecret"))
            costs.Add(("CloudFront's origin header, a Secrets Manager secret", Secret));
        foreach (var (service, entry) in file.Services)
        {
            var size = FargateSize.For(entry.Memory, entry.Cpus);
            var copies = file.Count(env, service);
            costs.Add(
                (
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{service}: {copies} Fargate task(s), {size.Describe()} each"
                    ),
                    copies * size.Monthly
                )
            );
        }
        if (
            string.Equals(env.Profile, DeployEnvironment.Try, StringComparison.Ordinal)
            && env.Network is null
        )
            costs.Add(
                (
                    string.Create(CultureInfo.InvariantCulture, $"{tasks} public task address(es)"),
                    tasks * PublicAddress
                )
            );

        yield return "Idle cost, roughly (us-east-1 on-demand prices; traffic, storage growth, logs and CloudFront extra):";
        foreach (var (what, monthly) in costs)
            yield return $"  {Money(monthly), 9}  {what}";
        yield return $"  {Money(costs.Sum(c => c.Monthly)), 9}  a month";
    }

    private static IEnumerable<string> ResourceLines(
        string name,
        DeployEnvironment env,
        JsonObject template
    )
    {
        var resources = (JsonObject)template["Resources"].NotNull();
        yield return $"{name} ({env.Profile}, {env.Region}) has {resources.Count} resources:";
        foreach (
            var group in resources
                .Select(r => r.Value.NotNull()["Type"].NotNull().GetValue<string>())
                .GroupBy(t => t, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
        )
            yield return $"  {group.Count(), 3}  {group.Key}";
    }

    private static string Money(decimal amount) =>
        "$" + amount.ToString("0.00", CultureInfo.InvariantCulture);
}

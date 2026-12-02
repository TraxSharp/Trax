using Trax.Core.Junction;

namespace Trax.Scheduler.Sandbox.Tests.Fakes;

/// <summary>Returns the text, and counts the run.</summary>
internal sealed class EchoInSandbox : Junction<EchoRequest, string>
{
    public override Task<string> Run(EchoRequest input)
    {
        EchoInSandboxTrain.CountRun();
        return Task.FromResult(input.Text);
    }
}

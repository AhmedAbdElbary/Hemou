using Hemou.Application.Workflow;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public sealed class ConfiguredWorkflowsSettingsProvider(IOptions<WorkflowsOptions> options)
    : IWorkflowsSettingsProvider
{
    public WorkflowsSettings GetSettings()
    {
        var opts = options.Value;
        return new WorkflowsSettings(
            opts.ApprovalExpiryMinutes,
            opts.EnforceSeparationOfDuties,
            opts.MaxStepsPerRun,
            opts.MinRemainingTokenLifetimeSeconds,
            opts.ExpirySweepIntervalSeconds);
    }
}

using Hemou.Application.Workflow.Contracts;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Workflow;

public sealed class ToolInvocationAuditedLoggerHandler(ILogger<ToolInvocationAuditedLoggerHandler> logger)
    : INotificationHandler<ToolInvocationAudited>
{
    public ValueTask Handle(ToolInvocationAudited notification, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Audit: ToolInvocation Tool={ToolName} User={UserSubject} Status={Status} DurationMs={DurationMs}",
            notification.ToolName,
            notification.UserSubject,
            notification.Status,
            notification.DurationMs);

        return ValueTask.CompletedTask;
    }
}

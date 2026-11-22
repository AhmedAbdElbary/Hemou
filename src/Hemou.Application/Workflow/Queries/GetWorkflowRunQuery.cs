using Hemou.Application.Workflow.Contracts;
using Mediator;

namespace Hemou.Application.Workflow.Queries;

public sealed record GetWorkflowRunQuery(Guid WorkflowRunId) : IQuery<WorkflowRunDto?>;

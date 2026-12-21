using Saffron.Core.Definitions;

namespace Saffron.Core.Workflows;

/// <summary>
/// Which blocks this build runs (feature 0013, AC-3; ADR 0051): since 4b's stream C every block but <c>publish</c> and
/// <c>call</c> (feature 0016), and since feature 0035 <c>publish</c> too. A valid file that uses another block is listed and
/// cannot be chosen, with the block it uses; no slice of the build plan is named (DQ-146).
/// </summary>
public static class WorkflowSupport
{
    /// <summary>The first block, in file order, that this build does not run; null when it runs them all.</summary>
    public static WorkflowBlock? FirstNotRun(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.AllBlocks().FirstOrDefault(block => block is CallBlock);
    }

    /// <summary>The line the menu shows for <paramref name="block"/>.</summary>
    public static string Reason(WorkflowBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return $"Uses a {block.Kind} block, which this version of Saffron can't run yet.";
    }

    /// <summary>The field a gate returns that holds one of its answers.</summary>
    private const string GateDecision = "decision";

    /// <summary>
    /// Why a report's headline cannot name its field (review of 3206997, Minor 5, and infosec's note on it), at the report's
    /// line: a headline shows a value from a closed set, so the field is a <c>one_of</c> or boolean field an agent step
    /// declares, or a gate's decision. Null when every headline names one.
    /// </summary>
    /// <param name="returnsOf">What the agent of that name declares it returns; null when it is not known.</param>
    public static (int Line, string Message)? HeadlineProblem(WorkflowDefinition workflow, Func<string, ReturnsDeclaration?> returnsOf)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(returnsOf);
        foreach (ReportBlock report in workflow.AllBlocks().OfType<ReportBlock>())
        {
            if (report.Headline is not { } headline)
            {
                continue;
            }

            string step = headline.Field.Name;
            string name = headline.Field.Fields[0];
            bool closed = workflow.AllBlocks().FirstOrDefault(block => block.Id == step) switch
            {
                AgentBlock agent => returnsOf(agent.Agent)?.Fields.FirstOrDefault(field => field.Name == name) is { Type: ReturnFieldType.OneOf or ReturnFieldType.Boolean },
                GateBlock => name == GateDecision,
                _ => false,
            };
            if (!closed)
            {
                return (report.Line, $"{headline.Field} is not a one_of or boolean field that {step} returns, so a headline cannot name it.");
            }
        }

        return null;
    }

    /// <summary>
    /// Feature 0035, AC-4: why a publish step's <c>body_from</c> cannot be read, at its step's line: it names a field the step
    /// it names does not return (an agent's declared output, a gate's, a run's, a report's or a publish step's own). Null when
    /// every <c>body_from</c> names one. The parser has already checked that it names one field of an earlier step.
    /// </summary>
    /// <param name="returnsOf">What the agent of that name declares it returns; null when it is not known.</param>
    public static (int Line, string Message)? BodyFromProblem(WorkflowDefinition workflow, Func<string, ReturnsDeclaration?> returnsOf)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(returnsOf);
        foreach (PublishBlock publish in workflow.AllBlocks().OfType<PublishBlock>())
        {
            if (publish.BodyFrom is not string bodyFrom || References.TryParse(bodyFrom, out _) is not { Kind: ReferenceKind.Step, Fields: [string name] } field)
            {
                continue;
            }

            bool returned = workflow.AllBlocks().FirstOrDefault(block => block.Id == field.Name) switch
            {
                AgentBlock agent => returnsOf(agent.Agent)?.Fields.Any(declared => declared.Name == name) == true,
                GateBlock => name is GateDecision or GateFeedback,
                RunBlock { Baseline: not null } => RunStepOutput.BaselineTypes.ContainsKey(name),
                RunBlock => RunStepOutput.Types.ContainsKey(name),
                ReportBlock => name == ReportPath,
                PublishBlock => PublishOutput.Types.ContainsKey(name),
                _ => false,
            };
            if (!returned)
            {
                return (publish.Line, $"body_from names {bodyFrom}, which {field.Name} does not return.");
            }
        }

        return null;
    }

    /// <summary>The field a gate returns with the user's words.</summary>
    private const string GateFeedback = "feedback";

    /// <summary>The field a report step returns.</summary>
    private const string ReportPath = "path";

    /// <summary>Whether <paramref name="step"/> is given <c>thread.diff</c> (feature 0016, section 7): its message is composed once the step's snapshot is taken.</summary>
    public static bool GivesDiff(AgentBlock step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.With.Any(given => GivesDiff(given.Value));
    }

    private static bool GivesDiff(WithValue value) => value switch
    {
        WithReference { Reference: { Kind: ReferenceKind.Thread, Name: References.Diff } } => true,
        WithList list => list.Items.Any(GivesDiff),
        _ => false,
    };
}

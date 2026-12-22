namespace Saffron.Core.Workflows;

/// <summary>What a reference names (ADR 0010; feature 0013, section 1).</summary>
public enum ReferenceKind
{
    /// <summary><c>&lt;id&gt;.&lt;field&gt;</c>: a field of the latest completed execution of a step; a bare id only in <c>is skipped</c>.</summary>
    Step,

    /// <summary><c>inputs.&lt;name&gt;</c>.</summary>
    Input,

    /// <summary><c>thread.task</c> or <c>thread.diff</c>.</summary>
    Thread,
}

/// <summary>A reference: <see cref="Name"/> is the step id, the input or <c>task</c>/<c>diff</c>; <see cref="Fields"/> the path into a step's JSON.</summary>
public sealed record Reference(ReferenceKind Kind, string Name, IReadOnlyList<string> Fields)
{
    /// <summary>Equal by content: two references to the same field are the same reference.</summary>
    public bool Equals(Reference? other) =>
        other is not null && Kind == other.Kind && string.Equals(Name, other.Name, StringComparison.Ordinal) && Fields.SequenceEqual(other.Fields, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Kind, Name, Fields.Count);

    public override string ToString() => Kind switch
    {
        ReferenceKind.Input => "inputs." + Name,
        ReferenceKind.Thread => "thread." + Name,
        _ => Fields.Count == 0 ? Name : Name + "." + string.Join('.', Fields),
    };
}

/// <summary>A value a step is given (<c>with:</c>).</summary>
public abstract record WithValue;

public sealed record WithLiteral(string Text) : WithValue;

public sealed record WithReference(Reference Reference) : WithValue;

public sealed record WithList(IReadOnlyList<WithValue> Items) : WithValue;

/// <summary>One <c>with:</c> entry, in file order.</summary>
public sealed record WithEntry(string Name, WithValue Value);

/// <summary>A literal in a condition.</summary>
public enum LiteralKind
{
    Text,
    Number,
    Boolean,
    Null,
}

/// <summary>A condition's literal: the string unescaped, the number as written, <c>true</c>/<c>false</c>, or <c>null</c>.</summary>
public sealed record Literal(LiteralKind Kind, string Text);

public enum CompareOp
{
    Equal,
    NotEqual,
    Greater,
    Less,
    GreaterOrEqual,
    LessOrEqual,
}

/// <summary>A condition, parsed to a tree and never evaluated as code (ADR 0010).</summary>
public abstract record Condition;

public sealed record CompareCondition(Reference Reference, CompareOp Op, Literal Value) : Condition;

public sealed record InCondition(Reference Reference, IReadOnlyList<Literal> Values) : Condition;

/// <summary><c>&lt;id&gt; is skipped</c>.</summary>
public sealed record SkippedCondition(string StepId) : Condition;

public sealed record AllCondition(IReadOnlyList<Condition> Conditions) : Condition;

public sealed record AnyCondition(IReadOnlyList<Condition> Conditions) : Condition;

/// <summary><c>context:</c>. Fresh is the default (feature 0013, AC-7).</summary>
public enum StepContext
{
    Fresh,
    Continue,
}

/// <summary>What a loop does when <c>max_rounds</c> is reached (ADR 0010).</summary>
public enum OnExhausted
{
    Ask,
    Fail,
    Continue,
}

/// <summary>A step's <c>limits:</c>: parsed and kept, not enforced in 4a.</summary>
public sealed record StepLimits(int? Turns, decimal? BudgetUsd);

/// <summary>A block of a workflow. <see cref="Id"/> is set on every agent step (generated when not written) and where written on others. <see cref="Line"/> is 1-based.</summary>
public abstract record WorkflowBlock(string? Id, int Line)
{
    /// <summary>The block's kind as written in the file.</summary>
    public abstract string Kind { get; }

    /// <summary>
    /// Saffron's own block, never in a file: the check before the change and its question (feature 0023, AC-8). Not counted in
    /// "Step N", not drawn in the strip, and named by Saffron in the stage list.
    /// </summary>
    public bool Own { get; init; }
}

public sealed record AgentBlock(string StepId, int Line, string Agent, IReadOnlyList<WithEntry> With, StepContext Context, StepLimits? Limits)
    : WorkflowBlock(StepId, Line)
{
    public override string Kind => "agent";
}

public sealed record LoopBlock(string? Id, int Line, Condition Until, int? MaxRounds, OnExhausted OnExhausted, IReadOnlyList<WorkflowBlock> Steps)
    : WorkflowBlock(Id, Line)
{
    public override string Kind => "loop";

    /// <summary><c>until:</c> as written in the file, for the strip's sentence (feature 0018, AC-4). Shown, never evaluated.</summary>
    public string UntilText { get; init; } = string.Empty;

    /// <summary>
    /// <c>stop_when_unchanged:</c> (feature 0028, AC-1; ADR 0069, point 1): a round that changed nothing ends the loop as if its
    /// rounds were used. True when not written, so a thread's copy from before the option stops too.
    /// </summary>
    public bool StopWhenUnchanged { get; init; } = true;
}

public sealed record IfBlock(string? Id, int Line, Condition When, IReadOnlyList<WorkflowBlock> Steps, IReadOnlyList<WorkflowBlock> Else)
    : WorkflowBlock(Id, Line)
{
    public override string Kind => "if";

    /// <summary><c>if:</c> as written in the file, for a Stages section's header (feature 0018, AC-1). Shown, never evaluated.</summary>
    public string WhenText { get; init; } = string.Empty;
}

public sealed record GateBlock(string StepId, int Line, IReadOnlyList<Reference> Show, IReadOnlyList<string> Answers)
    : WorkflowBlock(StepId, Line)
{
    public override string Kind => "gate";
}

/// <summary><see cref="Command"/> is the line as written: a command, or <c>project.commands.&lt;name&gt;</c> (4b).</summary>
public sealed record RunBlock(string StepId, int Line, string Command, IReadOnlyList<WithEntry> With)
    : WorkflowBlock(StepId, Line)
{
    /// <summary>What a line that names a project's command starts with (feature 0016, section 6).</summary>
    public const string ProjectCommandsPrefix = "project.commands.";

    /// <summary>A run step's kind, which a report names as the step's doer (feature 0016, section 8).</summary>
    public const string KindName = "run";

    public override string Kind => KindName;

    /// <summary>
    /// <c>optional: true</c> (ADR 0064, point 1): when the project has no such command, the step does not run and is skipped,
    /// as an <c>if</c> passes a step over. Only a step that names a project command can be optional.
    /// </summary>
    public bool Optional { get; init; }

    /// <summary>
    /// <c>baseline:</c> (feature 0028, AC-3): the earlier run step, or Saffron's own check before the change, that this step is
    /// judged against; null for none.
    /// </summary>
    public string? Baseline { get; init; }

    /// <summary>The name in <c>project.commands.&lt;name&gt;</c>, from the thread's copy of <c>.saffron/commands.yml</c>; null for a line run as written.</summary>
    public string? ProjectCommand =>
        Command.StartsWith(ProjectCommandsPrefix, StringComparison.Ordinal) && References.StepIdPattern().IsMatch(Command[ProjectCommandsPrefix.Length..])
            ? Command[ProjectCommandsPrefix.Length..]
            : null;
}

/// <summary>A report of every step so far, written to Saffron's own store (ADR 0063, point 10), never the working folder.</summary>
public sealed record ReportBlock(string? Id, int Line, string From)
    : WorkflowBlock(Id, Line)
{
    public override string Kind => "report";

    /// <summary>What the report's first line and the Done row name (infosec's final review of 4c, M-1); null for none.</summary>
    public ReportHeadline? Headline { get; init; }
}

/// <summary>
/// A report's <c>headline:</c> (infosec's final review of 4c, M-1): "&lt;title&gt;: &lt;the last value of field&gt;", or
/// "&lt;title&gt;: skipped" when the step was last passed over.
/// </summary>
/// <param name="Field">The step's field it reads, such as <c>infosec.verdict</c>: a step reference with one field.</param>
public sealed record ReportHeadline(string Title, Reference Field);

public sealed record PublishBlock(string StepId, int Line, string? BodyFrom)
    : WorkflowBlock(StepId, Line)
{
    public override string Kind => "publish";

    /// <summary>The step names <c>pull_request:</c> (feature 0036, AC-9): it completes only once the pull request is open.</summary>
    public bool PullRequest { get; init; }
}

public sealed record CallBlock(string? Id, int Line, string Workflow, IReadOnlyList<WithEntry> With)
    : WorkflowBlock(Id, Line)
{
    public override string Kind => "call";
}

/// <summary>An input: from the thread's task, or a default value, or neither (null until 4c's start form).</summary>
public sealed record WorkflowInput(string Name, bool FromTask, string? Default);

/// <summary>A workflow file as parsed (feature 0013, section 1). <see cref="File"/> is the file name without <c>.yml</c>.</summary>
public sealed record WorkflowDefinition(string File, string Name, string? Description, IReadOnlyList<WorkflowInput> Inputs, IReadOnlyList<WorkflowBlock> Steps)
{
    /// <summary>Every block, depth first in file order, an if's steps before its else.</summary>
    public IEnumerable<WorkflowBlock> AllBlocks() => Walk(Steps);

    /// <summary>The project commands its run steps name, each once, in file order (feature 0016, section 6).</summary>
    public IReadOnlyList<string> ProjectCommands() => [.. AllBlocks().OfType<RunBlock>().Select(step => step.ProjectCommand).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>The project commands a run step that is not optional names, each once, in file order (ADR 0064): those the project must have.</summary>
    public IReadOnlyList<string> RequiredProjectCommands() =>
        [.. AllBlocks().OfType<RunBlock>().Where(step => !step.Optional).Select(step => step.ProjectCommand).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>Each agent step's agent, in file order, a repeated agent each time (the chip's row, DQ-124).</summary>
    public IReadOnlyList<string> StepAgents() => [.. AllBlocks().OfType<AgentBlock>().Select(step => step.Agent)];

    /// <summary>The agents the workflow names, each once, in file order.</summary>
    public IReadOnlyList<string> AgentNames() => [.. AllBlocks().OfType<AgentBlock>().Select(step => step.Agent).Distinct(StringComparer.Ordinal)];

    private static IEnumerable<WorkflowBlock> Walk(IReadOnlyList<WorkflowBlock> blocks)
    {
        foreach (WorkflowBlock block in blocks)
        {
            yield return block;
            IEnumerable<WorkflowBlock> inner = block switch
            {
                LoopBlock loop => Walk(loop.Steps),
                IfBlock branch => Walk(branch.Steps).Concat(Walk(branch.Else)),
                _ => [],
            };
            foreach (WorkflowBlock child in inner)
            {
                yield return child;
            }
        }
    }
}

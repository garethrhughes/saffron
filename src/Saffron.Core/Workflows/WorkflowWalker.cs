using System.Text.Json;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Workflows;

/// <summary>Which of an <c>if</c>'s lists a frame below it indexes.</summary>
public enum Branch
{
    Then,
    Else,
}

/// <summary>
/// One level of the cursor (feature 0016, section 2; ADR 0058, point 1): <see cref="Index"/> in its list. When the block at
/// <see cref="Index"/> is a loop or an if that the cursor is inside, <see cref="Round"/> is the loop's round (1-based) or
/// <see cref="Branch"/> the if's branch taken, and the next frame indexes that list.
/// </summary>
public sealed record Frame(int Index, int? Round = null, Branch? Branch = null);

/// <summary>Where a walk stopped.</summary>
public enum WalkStop
{
    /// <summary>At a step to run.</summary>
    Step,

    /// <summary>Past the workflow's last block.</summary>
    Ended,

    /// <summary>At a loop's end with its rounds used, its <c>until</c> false, and <c>on_exhausted: ask</c>.</summary>
    Ask,

    /// <summary>As <see cref="Ask"/>, with <c>on_exhausted: fail</c>.</summary>
    Fail,

    /// <summary>At a gate, which the user answers (feature 0016, section 5).</summary>
    Gate,

    /// <summary>
    /// At the step that ran, outside any loop, which returned <c>blocked</c> (feature 0028, AC-5): the cursor stays on it and
    /// the user is asked, as at a loop whose rounds ran out.
    /// </summary>
    Held,
}

/// <summary>Something a walk wrote: a condition evaluated, or a step passed over.</summary>
public abstract record WalkEvent;

/// <summary>A condition evaluated: the block's path, <c>if</c> or <c>until</c>, its result, and for <c>until</c> the round that ended. Never a value.</summary>
public sealed record ConditionEvaluated(IReadOnlyList<Frame> Path, string Kind, bool Result, int? Round) : WalkEvent
{
    /// <summary>Feature 0028, AC-1: an <c>until</c> that was false, the round's fingerprint (<see cref="RoundFingerprint"/>); null when not judged.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Feature 0028: an <c>until</c> that was false and ended its loop, why; null when the loop goes round again.</summary>
    public LoopEndReason? Ended { get; init; }

    /// <summary>
    /// ADR 0069, amendment 2: the agent step whose <c>blocked</c> ended the loop once the rest of its round ran; null when the
    /// round stopped at the agent (the step is then the one that ran last) or no agent is blocked.
    /// </summary>
    public string? BlockedStep { get; init; }

    /// <summary>ADR 0069, amendment 2: the loop's condition was met in the round <see cref="BlockedStep"/> ended; the loop still asks.</summary>
    public bool Met { get; init; }

    /// <summary>Feature 0051, AC-15: the condition was met, and before the loop ends its check runs again, for the projects that have not passed on the files as they are.</summary>
    public bool CheckAgain { get; init; }

    /// <summary>Feature 0051, AC-15: the condition was met with such projects left, and this check step was passed over in the round, so it doesn't run again.</summary>
    public string? CheckPassedOver { get; init; }
}

/// <summary>
/// A step in an if's branch not taken, or an optional run step whose command the project lacks (ADR 0058, point 2: a skip is
/// an execution; ADR 0064).
/// </summary>
/// <param name="Reason">Why, when no condition did it: <see cref="SkipReasons.NoCommand"/>; null for a branch not taken.</param>
public sealed record StepSkipped(string Step, IReadOnlyList<Frame> Path, string? Reason = null) : WalkEvent;

/// <summary>A walk's result: where the cursor is now, what was written on the way, and why it stopped.</summary>
public sealed record Walk(IReadOnlyList<Frame> Frames, IReadOnlyList<WalkEvent> Events, WalkStop Stop)
{
    /// <summary>
    /// Feature 0028: why the last loop the walk ended without its condition met ended (its rounds, unchanged, blocked), or
    /// blocked for a step held outside a loop; null when none did.
    /// </summary>
    public LoopEndReason? Ended => Stop == WalkStop.Held ? LoopEndReason.Blocked : Events.OfType<ConditionEvaluated>().LastOrDefault(condition => condition.Ended is not null)?.Ended;

    /// <summary>Feature 0051, AC-15: the cursor is back at the check of a loop that is about to end, for one more run of it; after that the loop's condition is read again.</summary>
    public bool CheckAgain => Events is [.., ConditionEvaluated { CheckAgain: true }];
}

/// <summary>What a cursor points at.</summary>
public enum PlaceKind
{
    /// <summary>A step to run, or that is running.</summary>
    Step,

    /// <summary>Past the workflow's last block.</summary>
    Ended,

    /// <summary>A loop's end, its rounds used: waiting for the user's answer, or failed until Retry.</summary>
    Exhausted,

    /// <summary>A gate, waiting for the user's sign-off (feature 0016, section 5).</summary>
    Gate,
}

/// <summary>What a cursor resolves to: the step's id and its number in file order (1-based), and the round of the innermost loop around it.</summary>
public sealed record WorkflowPlace(PlaceKind Kind, string? Step, int? Number, int? Round);

/// <summary>
/// The workflow as a tree the cursor walks (feature 0016, sections 2 to 4). Pure: it reads the values it is given and
/// returns the cursor it moved to and the events to write with it; the runner writes them in one command.
/// </summary>
public sealed class WorkflowWalker
{
    public const string IfKind = "if";
    public const string UntilKind = "until";

    private readonly Dictionary<WorkflowBlock, int> _numbers = new(ReferenceEqualityComparer.Instance);

    /// <summary>The project's commands as the thread's copy holds them; an optional step whose command is not here is skipped.</summary>
    private readonly IReadOnlyDictionary<string, string> _commands;

    /// <param name="commands">The thread's copy of the project's commands (ADR 0064); none when null.</param>
    public WorkflowWalker(WorkflowDefinition definition, IReadOnlyDictionary<string, string>? commands = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        _commands = commands ?? new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (WorkflowBlock block in definition.AllBlocks().Where(block => IsStep(block) && !block.Own))
        {
            _numbers[block] = _numbers.Count + 1;
        }
    }

    public WorkflowDefinition Definition { get; }

    /// <summary>How many steps the workflow has, at any depth: what "Step N" counts.</summary>
    public int StepCount => _numbers.Count;

    /// <summary>An optional run step whose command the project does not have (ADR 0064, point 1): it is skipped, never run.</summary>
    public bool IsUnavailable(WorkflowBlock block) => block is RunBlock { Optional: true, ProjectCommand: string command } && !_commands.ContainsKey(command);

    /// <summary>A block that runs as a step: anything but a loop or an if.</summary>
    public static bool IsStep(WorkflowBlock block) => block is not (LoopBlock or IfBlock);

    /// <summary>The step's number in file order, depth first, an if's steps before its else (1-based).</summary>
    public int Number(WorkflowBlock step) => _numbers[step];

    /// <summary>As <see cref="Number"/>; null for Saffron's own step, which has none (feature 0023, AC-8).</summary>
    public int? NumberOrNull(WorkflowBlock step) => _numbers.TryGetValue(step, out int number) ? number : null;

    /// <summary>The round of every loop the cursor is inside, innermost first (feature 0034, AC-11); empty outside every loop.</summary>
    public static IReadOnlyList<int> RoundsOf(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        List<int> rounds = [];
        for (int depth = at.Count - 2; depth >= 0; depth--)
        {
            if (at[depth].Round is int round)
            {
                rounds.Add(round);
            }
        }

        return rounds;
    }

    /// <summary>The round of the innermost loop the cursor is inside, or null outside every loop.</summary>
    public static int? RoundOf(IReadOnlyList<Frame> at) => RoundsOf(at) is [int innermost, ..] ? innermost : null;

    /// <summary>The step at <paramref name="at"/>, or null when it is past the end, at an exhausted loop's end, or does not resolve.</summary>
    public WorkflowBlock? StepAt(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        if (Place(at) is not { Kind: PlaceKind.Step })
        {
            return null;
        }

        IReadOnlyList<WorkflowBlock> list = ListAt(at, at.Count - 1);
        return list[at[^1].Index];
    }

    /// <summary>The gate at <paramref name="at"/>, or null when the cursor is anywhere else.</summary>
    public GateBlock? GateAt(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        return Place(at) is { Kind: PlaceKind.Gate } ? (GateBlock)ListAt(at, at.Count - 1)[at[^1].Index] : null;
    }

    /// <summary>The innermost loop the cursor's block is in, or null outside every loop.</summary>
    public LoopBlock? LoopAround(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        for (int depth = at.Count - 2; depth >= 0; depth--)
        {
            if (ListAt(at, depth)[at[depth].Index] is LoopBlock loop)
            {
                return loop;
            }
        }

        return null;
    }

    /// <summary>The exhausted loop the cursor is at the end of, or null.</summary>
    public LoopBlock? ExhaustedLoop(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        return Place(at) is { Kind: PlaceKind.Exhausted } ? (LoopBlock)ListAt(at, at.Count - 2)[at[^2].Index] : null;
    }

    /// <summary>
    /// What <paramref name="at"/> points at, or null when it does not resolve against the workflow (the thread fails closed,
    /// feature 0016, section 2): every frame but the last at a loop with its round (1 or more) or an if with its branch; the
    /// last at a step, past the top list's end, or at a loop list's end.
    /// </summary>
    public WorkflowPlace? Place(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        if (at.Count == 0)
        {
            return null;
        }

        IReadOnlyList<WorkflowBlock> list = Definition.Steps;
        WorkflowBlock? parent = null;
        for (int depth = 0; depth < at.Count; depth++)
        {
            Frame frame = at[depth];
            bool last = depth == at.Count - 1;
            if (frame.Index < 0 || frame.Index > list.Count || (frame.Index == list.Count && !last))
            {
                return null;
            }

            if (last)
            {
                if (frame.Round is not null || frame.Branch is not null)
                {
                    return null;
                }

                if (frame.Index == list.Count)
                {
                    return parent switch
                    {
                        null => new WorkflowPlace(PlaceKind.Ended, null, null, null),
                        LoopBlock => new WorkflowPlace(PlaceKind.Exhausted, null, null, RoundOf(at)),
                        _ => null,
                    };
                }

                WorkflowBlock step = list[frame.Index];
                return IsStep(step) ? new WorkflowPlace(step is GateBlock ? PlaceKind.Gate : PlaceKind.Step, step.Id, NumberOrNull(step), RoundOf(at)) : null;
            }

            parent = list[frame.Index];
            switch (parent)
            {
                case LoopBlock loop when frame is { Round: >= 1, Branch: null }:
                    list = loop.Steps;
                    break;
                case IfBlock branch when frame is { Round: null, Branch: Branch taken }:
                    list = taken == Branch.Then ? branch.Steps : branch.Else;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>From the workflow's first block to its first step to run.</summary>
    public Walk Start(IWorkflowValues values) => new Walking(this, [new Frame(0)], values).Settle();

    /// <summary>After the step or gate at <paramref name="at"/> ended: on to the next step to run, through any if or loop's end.</summary>
    /// <param name="heedBlocked">
    /// Feature 0028, AC-5: an agent step that returned <c>blocked</c> ends its loop at once, or outside a loop is
    /// <see cref="WalkStop.Held"/>. False to go on past a held step the user accepted.
    /// </param>
    public Walk Advance(IReadOnlyList<Frame> at, IWorkflowValues values, bool heedBlocked = true)
    {
        Walking walking = new(this, Place(at)?.Kind == PlaceKind.Gate ? Resolved(at, PlaceKind.Gate) : Resolved(at, PlaceKind.Step), values);
        if (heedBlocked && StepAt(at) is AgentBlock step && IsBlocked(step, values))
        {
            int? loop = LoopDepth(at);
            if (loop is not int depth)
            {
                return new Walk([.. at], [], WalkStop.Held);
            }

            if (!values.BlockedRoundChanged)
            {
                walking.EndRoundBlocked(depth);
                return walking.Settle();
            }

            // ADR 0069, amendment 2: the round changed the working tree, so its checks and review still run; the loop ends
            // and asks at the round's end (BlockedInRound).
        }

        walking.Next();
        return walking.Settle();
    }

    /// <summary>Feature 0051, AC-15: after the check that ran again before its loop ended: to that loop's end, past the steps after the check, where its condition is read once more.</summary>
    public Walk AfterCheckAgain(IReadOnlyList<Frame> at, IWorkflowValues values)
    {
        Walking walking = new(this, IsCheckInLoop(at) ? [.. at] : throw new InvalidOperationException("No check of a loop is at the cursor."), values);
        walking.EndRoundChecked(LoopDepth(at)!.Value);
        return walking.Settle();
    }

    /// <summary>Whether the cursor is at a run of the project's check in a loop: the only place it can be run again before the loop ends.</summary>
    public bool IsCheckInLoop(IReadOnlyList<Frame> at) => StepAt(at) is WorkflowBlock step && IsCheck(step) && LoopDepth(at) is not null;

    /// <summary>A run of the project's check, which is each of its projects'.</summary>
    public static bool IsCheck(WorkflowBlock block) => block is RunBlock { ProjectCommand: StartingCheck.Command };

    /// <summary>Feature 0028, AC-5: the step's latest output has a <c>blocked</c> that is not empty.</summary>
    public static bool IsBlocked(AgentBlock step, IWorkflowValues values)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(values);
        return values.Resolve(new Reference(ReferenceKind.Step, step.StepId, [Definitions.BlockedField.Name])) is { ValueKind: JsonValueKind.String } blocked
            && !string.IsNullOrWhiteSpace(blocked.GetString());
    }

    /// <summary>
    /// ADR 0069, amendment 2: names the round of the innermost loop the cursor's block is in (the loop's path with the round of
    /// every loop around it), so two rounds never share a name; null outside every loop.
    /// </summary>
    public string? RoundKey(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        return LoopDepth(at) is int depth ? RoundFingerprint.Key([.. at.Take(depth + 1)]) : null;
    }

    /// <summary>The <see cref="RoundKey"/> of the round of every loop the cursor's block is in, outermost first.</summary>
    public IReadOnlyList<string> RoundKeys(IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        List<string> keys = [];
        for (int depth = 0; depth < at.Count - 1; depth++)
        {
            if (ListAt(at, depth)[at[depth].Index] is LoopBlock)
            {
                keys.Add(RoundFingerprint.Key([.. at.Take(depth + 1)]));
            }
        }

        return keys;
    }

    /// <summary>The depth of the frame of the innermost loop the cursor's block is in, or null outside every loop.</summary>
    private int? LoopDepth(IReadOnlyList<Frame> at)
    {
        for (int depth = at.Count - 2; depth >= 0; depth--)
        {
            if (ListAt(at, depth)[at[depth].Index] is LoopBlock)
            {
                return depth;
            }
        }

        return null;
    }

    /// <summary>At an exhausted loop's end: one more round, from its first step (One more round; Retry after <c>fail</c>).</summary>
    public Walk NextRound(IReadOnlyList<Frame> at, IWorkflowValues values)
    {
        Walking walking = new(this, Resolved(at, PlaceKind.Exhausted), values);
        walking.NextRound();
        return walking.Settle();
    }

    /// <summary>At an exhausted loop's end: on after the loop (Accept as it is).</summary>
    public Walk LeaveLoop(IReadOnlyList<Frame> at, IWorkflowValues values)
    {
        Walking walking = new(this, Resolved(at, PlaceKind.Exhausted), values);
        walking.Pop();
        return walking.Settle();
    }

    private List<Frame> Resolved(IReadOnlyList<Frame> at, PlaceKind kind) =>
        Place(at)?.Kind == kind ? [.. at] : throw new InvalidOperationException("The cursor is not where this walk starts.");

    /// <summary>The list the frame at <paramref name="depth"/> indexes.</summary>
    private IReadOnlyList<WorkflowBlock> ListAt(IReadOnlyList<Frame> at, int depth)
    {
        IReadOnlyList<WorkflowBlock> list = Definition.Steps;
        for (int level = 0; level < depth; level++)
        {
            list = list[at[level].Index] switch
            {
                LoopBlock loop => loop.Steps,
                IfBlock branch => at[level].Branch == Branch.Else ? branch.Else : branch.Steps,
                _ => throw new InvalidOperationException("A frame below a step."),
            };
        }

        return list;
    }

    /// <summary>One walk: the cursor it moves, the events it writes, and the steps it passed over, which later conditions read as skipped.</summary>
    private sealed class Walking(WorkflowWalker walker, List<Frame> frames, IWorkflowValues values) : IWorkflowValues
    {
        private readonly List<WalkEvent> _events = [];
        private readonly HashSet<string> _skipped = new(StringComparer.Ordinal);

        /// <summary>The depths of the loops whose current round began in this walk: one that ends here ran no step.</summary>
        private readonly HashSet<int> _begun = [];

        /// <summary>The depth of the loop an agent's <c>blocked</c> ended (feature 0028, AC-5); null for none.</summary>
        private int? _blocked;

        /// <summary>The depth of the loop whose check has just run again (feature 0051, AC-15): it does so once for each time its condition is met. Null for none.</summary>
        private int? _checked;

        /// <summary>A step this walk passed over reads as null, as one passed over in an earlier walk does (feature 0026, round 2).</summary>
        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && _skipped.Contains(reference.Name) ? null : values.Resolve(reference);

        public bool IsSkipped(string stepId) => _skipped.Contains(stepId) || values.IsSkipped(stepId);

        public string? RoundDiff => values.RoundDiff;

        public RoundMark? LastRound(string loopKey) => values.LastRound(loopKey);

        public bool BlockedRoundChanged => values.BlockedRoundChanged;

        public int? RoundOf(string stepId) => _skipped.Contains(stepId) ? null : values.RoundOf(stepId);

        public bool IsCheckOwed => values.IsCheckOwed;

        public int CheckOrder(string stepId) => values.CheckOrder(stepId);

        /// <summary>To the end of the loop at <paramref name="depth"/>, whose round ends there because an agent is blocked.</summary>
        public void EndRoundBlocked(int depth)
        {
            ToEndOf(depth);
            _blocked = depth;
        }

        /// <summary>To the end of the loop at <paramref name="depth"/>, whose check has just run again.</summary>
        public void EndRoundChecked(int depth)
        {
            ToEndOf(depth);
            _checked = depth;
        }

        private void ToEndOf(int depth)
        {
            int steps = walker.ListAt(frames, depth + 1).Count;
            frames.RemoveRange(depth + 1, frames.Count - depth - 1);
            frames.Add(new Frame(steps));
        }

        /// <summary>Past the innermost frame's block.</summary>
        public void Next() => frames[^1] = new Frame(frames[^1].Index + 1);

        /// <summary>Out of the innermost list, past the block that holds it.</summary>
        public void Pop()
        {
            frames.RemoveAt(frames.Count - 1);
            Next();
        }

        /// <summary>At a loop list's end: the loop's next round from its first step.</summary>
        public void NextRound()
        {
            int depth = frames.Count - 2;
            frames[depth] = frames[depth] with { Round = frames[depth].Round + 1 };
            frames[^1] = new Frame(0);
            _begun.Add(depth);
        }

        public Walk Settle()
        {
            while (true)
            {
                int depth = frames.Count - 1;
                IReadOnlyList<WorkflowBlock> list = walker.ListAt(frames, depth);
                int index = frames[depth].Index;
                if (index < list.Count)
                {
                    switch (list[index])
                    {
                        case LoopBlock:
                            frames[depth] = new Frame(index, Round: 1);
                            frames.Add(new Frame(0));
                            _begun.Add(depth);
                            continue;
                        case IfBlock branch:
                            Branch(branch, depth);
                            continue;
                        case GateBlock:
                            return Done(WalkStop.Gate);
                        case RunBlock run when walker.IsUnavailable(run):
                            // ADR 0064, point 1: passed over as an if's branch is, so <id> is skipped holds and a condition reads its
                            // fields as null (a with: is given the last ones, marked; feature 0026).
                            _events.Add(new StepSkipped(run.StepId, [.. frames], SkipReasons.NoCommand));
                            _skipped.Add(run.StepId);
                            Next();
                            continue;
                        default:
                            return Done(WalkStop.Step);
                    }
                }

                if (depth == 0)
                {
                    return Done(WalkStop.Ended);
                }

                Frame outer = frames[depth - 1];
                if (walker.ListAt(frames, depth - 1)[outer.Index] is not LoopBlock loop)
                {
                    Pop();
                    continue;
                }

                int round = outer.Round!.Value;
                List<Frame> path = PathTo(depth - 1);
                if (_blocked == depth - 1)
                {
                    // Feature 0028, AC-5 (round 2): a round an agent's blocked ended never reads the loop's condition, which may
                    // read what a step of an earlier round left; the loop always ends Blocked, and asks (or fails under fail),
                    // whatever its on_exhausted: a blocked agent never goes on silently. Recorded as not met.
                    _blocked = null;
                    _events.Add(new ConditionEvaluated(path, UntilKind, false, round) { Ended = LoopEndReason.Blocked });
                    return Done(loop.OnExhausted == OnExhausted.Fail ? WalkStop.Fail : WalkStop.Ask);
                }

                bool until = ConditionEvaluator.Evaluate(loop.Until, this);
                if (BlockedInRound(walker.ListAt(frames, depth), round) is string blockedStep)
                {
                    // ADR 0069, amendment 2 (owner): an agent said blocked in a round that changed the tree; the rest of the
                    // round ran, and now the loop ends Blocked and asks (or fails under fail), whatever its on_exhausted, as
                    // at once, and even when its condition is met (Met). Recorded as not met, as a blocked round always is.
                    _events.Add(new ConditionEvaluated(path, UntilKind, false, round) { Ended = LoopEndReason.Blocked, BlockedStep = blockedStep, Met = until });
                    return Done(loop.OnExhausted == OnExhausted.Fail ? WalkStop.Fail : WalkStop.Ask);
                }

                if (until)
                {
                    bool isOwed = _checked != depth - 1 && IsCheckOwed;
                    _checked = null;
                    List<(string Step, List<Frame> At)> checks = isOwed ? ChecksIn(walker.ListAt(frames, depth), [.. frames.Take(depth)]) : [];
                    List<(string Step, List<Frame> At)> ran = [.. checks.Where(check => RoundOf(check.Step) == round && !IsSkipped(check.Step))];
                    if (ran.Count > 0)
                    {
                        // Feature 0051, AC-15: its own check, and with two the one that ran last. The round is still this one.
                        _events.Add(new ConditionEvaluated(path, UntilKind, until, round) { CheckAgain = true });
                        frames.Clear();
                        frames.AddRange(ran.MaxBy(check => CheckOrder(check.Step)).At);
                        return Done(WalkStop.Step);
                    }

                    _events.Add(new ConditionEvaluated(path, UntilKind, until, round) { CheckPassedOver = checks.Count > 0 ? checks[^1].Step : null });
                    Pop();
                    continue;
                }

                _checked = null;

                // Feature 0028: a round the same as the round before it, or (as built) one in which no step ran, which is at its
                // cap since the next would be the same round again, ends the loop as its cap does.
                string? fingerprint = loop.StopWhenUnchanged ? RoundFingerprint.Of(loop, this) : null;
                bool unchanged = fingerprint is not null && LastRound(RoundFingerprint.Key(path)) is RoundMark last
                    && last.Round == round - 1 && string.Equals(last.Fingerprint, fingerprint, StringComparison.Ordinal);
                bool roundsUsed = _begun.Contains(depth - 1) || (loop.MaxRounds is int max && round >= max);
                LoopEndReason? ended = unchanged ? LoopEndReason.Unchanged : roundsUsed ? LoopEndReason.Rounds : null;
                _events.Add(new ConditionEvaluated(path, UntilKind, until, round) { Fingerprint = fingerprint, Ended = ended });
                if (ended is null)
                {
                    NextRound();
                    continue;
                }

                switch (loop.OnExhausted)
                {
                    case OnExhausted.Continue:
                        Pop();
                        continue;
                    case OnExhausted.Fail:
                        return Done(WalkStop.Fail);
                    default:
                        return Done(WalkStop.Ask);
                }
            }
        }

        /// <summary>
        /// ADR 0069, amendment 2: the first agent step of the loop's round <paramref name="round"/> (its own list and the
        /// branches of its ifs, not an inner loop's) whose execution in that round said it is blocked; null for none.
        /// </summary>
        private string? BlockedInRound(IReadOnlyList<WorkflowBlock> blocks, int round)
        {
            foreach (WorkflowBlock block in blocks)
            {
                string? found = block switch
                {
                    AgentBlock agent when RoundOf(agent.StepId) == round && !IsSkipped(agent.StepId) && IsBlocked(agent, this) => agent.StepId,
                    IfBlock branch => BlockedInRound(branch.Steps, round) ?? BlockedInRound(branch.Else, round),
                    _ => null,
                };
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>The checks of a loop's own list and of its ifs' branches, not an inner loop's, each with the cursor at it; <paramref name="above"/> leads to the list.</summary>
        private static List<(string Step, List<Frame> At)> ChecksIn(IReadOnlyList<WorkflowBlock> blocks, List<Frame> above)
        {
            List<(string Step, List<Frame> At)> found = [];
            for (int index = 0; index < blocks.Count; index++)
            {
                switch (blocks[index])
                {
                    case RunBlock run when IsCheck(run):
                        found.Add((run.StepId, [.. above, new Frame(index)]));
                        break;
                    case IfBlock branch:
                        found.AddRange(ChecksIn(branch.Steps, [.. above, new Frame(index, Branch: Workflows.Branch.Then)]));
                        found.AddRange(ChecksIn(branch.Else, [.. above, new Frame(index, Branch: Workflows.Branch.Else)]));
                        break;
                    default:
                        break;
                }
            }

            return found;
        }

        /// <summary>Evaluates the if at <paramref name="depth"/>, passes over every step of the branch not taken, and enters the one taken.</summary>
        private void Branch(IfBlock branch, int depth)
        {
            int index = frames[depth].Index;
            bool result = ConditionEvaluator.Evaluate(branch.When, this);
            _events.Add(new ConditionEvaluated(PathTo(depth), IfKind, result, null));
            Branch taken = result ? Workflows.Branch.Then : Workflows.Branch.Else;
            Branch passed = result ? Workflows.Branch.Else : Workflows.Branch.Then;
            List<Frame> path = [.. frames.Take(depth), new Frame(index, Branch: passed)];
            Skip(passed == Workflows.Branch.Then ? branch.Steps : branch.Else, path);
            frames[depth] = new Frame(index, Branch: taken);
            frames.Add(new Frame(0));
        }

        private void Skip(IReadOnlyList<WorkflowBlock> blocks, List<Frame> path)
        {
            for (int index = 0; index < blocks.Count; index++)
            {
                switch (blocks[index])
                {
                    case LoopBlock loop:
                        Skip(loop.Steps, [.. path, new Frame(index)]);
                        break;
                    case IfBlock inner:
                        Skip(inner.Steps, [.. path, new Frame(index, Branch: Workflows.Branch.Then)]);
                        Skip(inner.Else, [.. path, new Frame(index, Branch: Workflows.Branch.Else)]);
                        break;
                    // Feature 0023: Saffron's own question, not asked when the check passed, is no step of the user's to list.
                    case { Own: true }:
                        break;
                    case { Id: string step } when blocks[index] is AgentBlock or GateBlock or RunBlock or PublishBlock:
                        _events.Add(new StepSkipped(step, [.. path, new Frame(index)]));
                        _skipped.Add(step);
                        break;
                    default:
                        break;
                }
            }
        }

        /// <summary>The path to the block at <paramref name="depth"/>: the frames above it as they are, and its own index.</summary>
        private List<Frame> PathTo(int depth) => [.. frames.Take(depth), new Frame(frames[depth].Index)];

        private Walk Done(WalkStop stop) => new([.. frames], [.. _events], stop);
    }
}

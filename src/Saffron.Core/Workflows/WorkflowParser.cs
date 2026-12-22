using System.Globalization;
using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Text;

namespace Saffron.Core.Workflows;

/// <summary>
/// Reads a workflow file (feature 0013, sections 1 and 2) over the tree <see cref="IYamlReader"/> builds. Pure: the store
/// reads the bytes. Throws <see cref="DefinitionFormatException"/> with the file's line, the first problem found.
/// </summary>
public static class WorkflowParser
{
    public const string Extension = ".yml";
    public const int MaxBytes = 256 * 1024;
    public const int MaxNameLength = 80;
    public const int MaxDepth = 8;
    public const int MaxBlocks = 200;
    public const int MaxConditionDepth = 4;
    public const int MaxConditions = 32;
    public const int MaxWith = 32;
    public const int MaxInputs = 32;
    public const int MaxRounds = 100;
    public const int MaxTurns = 1000;
    public const int MaxAnswers = 8;
    public const int MaxShown = 16;
    public const int MaxCommandLength = 4096;
    public const int MaxLiteralLength = 4096;
    public const int MaxHeadlineTitleLength = 64;

    public static IReadOnlyList<string> DefaultAnswers { get; } = ["accept", "revise", "stop"];

    private static readonly string[] Kinds = ["agent", "loop", "if", "gate", "run", "report", "publish", "call"];

    /// <summary>The block kinds the parser knows, in the order it looks for them. Shipped skill's drift tests read it (feature 0019, AC-6).</summary>
    public static IReadOnlyList<string> BlockKinds => Kinds;

    /// <summary>The keys a workflow file may have at its top.</summary>
    public static IReadOnlyList<string> FileKeys { get; } = ["name", "description", "inputs", "steps"];

    /// <summary>The keys an input may have.</summary>
    public static IReadOnlyList<string> InputKeys { get; } = ["from", "default"];

    /// <summary>The keys a step of each kind may have, its kind's own key among them.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> StepKeys { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["agent"] = ["agent", "id", "with", "context", "fresh_each_round", "limits"],
        ["loop"] = ["loop", "id"],
        ["if"] = ["if", "id", "steps", "else"],
        ["gate"] = ["gate", "id"],
        ["run"] = ["run", "id", "with", "optional", "baseline"],
        ["report"] = ["report", "id"],
        ["publish"] = ["publish", "id"],
        ["call"] = ["call", "id", "with"],
    };

    /// <summary>The keys inside a block's own value (<c>loop:</c>, <c>gate:</c>, ...), and inside an agent step's <c>limits:</c>, a publish's <c>pull_request:</c> and a report's <c>headline:</c>.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> InnerKeys { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["loop"] = ["until", "max_rounds", "on_exhausted", "stop_when_unchanged", "steps"],
        ["gate"] = ["show", "answers"],
        ["report"] = ["from", "save_to", "headline"],
        ["headline"] = ["title", "field"],
        ["publish"] = ["pull_request"],
        ["pull_request"] = ["body_from"],
        ["limits"] = ["turns", "budget_usd"],
    };

    /// <summary>The keys that join conditions: every part true, or any part true.</summary>
    public static IReadOnlyList<string> ConditionJoins { get; } = [AllJoin, AnyJoin];

    private const string AllJoin = "all";
    private const string AnyJoin = "any";

    /// <summary>What a workflow that still names <c>save_to</c> is told (ADR 0063, point 10).</summary>
    public const string SaveToGone =
        "save_to is no longer part of a workflow: Saffron keeps a workflow's report in its own store and shows it in the thread. Delete the save_to line.";

    /// <summary>Feature 0024, AC-2: what a workflow whose run step names <c>network</c> is told.</summary>
    public const string RunStepNetwork =
        "A run step cannot ask for the network. Delete the network line: an agent's command can ask for it, and the user approves each run.";

    /// <summary>Parses <paramref name="text"/>, the file <c>&lt;file&gt;.yml</c>.</summary>
    public static WorkflowDefinition Parse(IYamlReader reader, string fileName, string text)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(text);
        string file = Path.GetFileNameWithoutExtension(fileName);
        if (!FrontMatter.NamePattern().IsMatch(file) || !fileName.EndsWith(Extension, StringComparison.Ordinal))
        {
            throw new DefinitionFormatException(null, $"The file name is not lower-case letters, digits and hyphens, ending {Extension}.");
        }

        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
        {
            throw new DefinitionFormatException(null, $"The file is larger than {MaxBytes / 1024} KiB.");
        }

        YamlNode root;
        try
        {
            root = reader.Read(text);
        }
        catch (YamlReadException failure)
        {
            throw new DefinitionFormatException(failure.Line, failure.DuplicateKey ? "A key appears twice." : failure.Message, failure);
        }

        if (root is not YamlMap map)
        {
            throw new DefinitionFormatException(root.Line, "The file is not a set of keys and values.");
        }

        Known(map, [.. FileKeys]);
        string name = Text(Required(map, "name"), "name", MaxNameLength);
        string? description = map.Find("description") is { } d ? Text(d, "description", AgentParser.MaxDescriptionLength) : null;
        List<WorkflowInput> inputs = map.Find("inputs") is { } i ? Inputs(i) : [];

        State state = new(inputs);
        IReadOnlyList<RawBlock> raw = Blocks(Required(map, "steps"), "steps", depth: 1, state);
        state.GenerateIds();
        IReadOnlyList<WorkflowBlock> steps = Build(raw, state);
        state.CheckReferences();
        CheckBaselines(steps, state);
        CheckBodyFrom(steps, state);
        return new WorkflowDefinition(file, name, description, inputs, steps);
    }

    /// <summary>A block read but not built: an agent step's id is given after every written id is known.</summary>
    private sealed record RawBlock(YamlMap Map, string Kind, string? Id, IReadOnlyList<RawBlock> Steps, IReadOnlyList<RawBlock> Else)
    {
        public string? GivenId { get; set; }
    }

    private sealed class State(List<WorkflowInput> inputs)
    {
        public HashSet<string> Ids { get; } = new(StringComparer.Ordinal);

        public List<RawBlock> Unnamed { get; } = [];

        public List<(Reference Reference, int Line)> Uses { get; } = [];

        public List<(string Id, int Line)> Skips { get; } = [];

        /// <summary>Each run step's <c>baseline:</c> line (feature 0028), for its problem's line.</summary>
        public Dictionary<RunBlock, int> BaselineLines { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each publish step's <c>body_from:</c> line (feature 0035, AC-4), for its problem's line.</summary>
        public Dictionary<PublishBlock, int> BodyFromLines { get; } = new(ReferenceEqualityComparer.Instance);

        public int Count { get; set; }

        public void GenerateIds()
        {
            Dictionary<string, int> used = new(StringComparer.Ordinal);
            foreach (RawBlock block in Unnamed)
            {
                // Feature 0016, section 8: a report with no id is named as an agent step is, by its kind.
                string agent = block.Kind == "report" ? "report" : ((YamlScalar)block.Map.Find("agent")!).Value;
                int n = used.GetValueOrDefault(agent);
                string id;
                do
                {
                    n++;
                    id = n == 1 ? agent : string.Create(CultureInfo.InvariantCulture, $"{agent}-{n}");
                }
                while (Ids.Contains(id) || References.IsReservedId(id) || StartingCheck.IsOwnId(id) || id == Projects.CommandFinder.StepId);

                used[agent] = n;
                Ids.Add(id);
                block.GivenId = id;
            }
        }

        public void CheckReferences()
        {
            foreach ((Reference reference, int line) in Uses)
            {
                if (reference.Kind == ReferenceKind.Step && !Ids.Contains(reference.Name))
                {
                    throw new DefinitionFormatException(line, $"{reference} names the step {reference.Name}, which is not in this workflow.");
                }

                if (reference.Kind == ReferenceKind.Input && !inputs.Any(input => input.Name == reference.Name))
                {
                    throw new DefinitionFormatException(line, $"{reference} names the input {reference.Name}, which inputs does not declare.");
                }
            }

            foreach ((string id, int line) in Skips)
            {
                if (!Ids.Contains(id))
                {
                    throw new DefinitionFormatException(line, $"{id} is skipped names a step that is not in this workflow.");
                }
            }
        }
    }

    private static List<WorkflowInput> Inputs(YamlNode node)
    {
        if (node is not YamlMap map)
        {
            throw new DefinitionFormatException(node.Line, "inputs is not a set of keys and values.");
        }

        if (map.Entries.Count > MaxInputs)
        {
            throw new DefinitionFormatException(node.Line, $"inputs has more than {MaxInputs} entries.");
        }

        List<WorkflowInput> inputs = [];
        foreach ((YamlScalar key, YamlNode value) in map.Entries)
        {
            if (!References.FieldPattern().IsMatch(key.Value))
            {
                throw new DefinitionFormatException(key.Line, $"The input {key.Value} is not lower-case letters, digits and underscores.");
            }

            if (value is not YamlMap spec)
            {
                throw new DefinitionFormatException(value.Line, $"The input {key.Value} is not {{ from: task }} or {{ default: <value> }}.");
            }

            Known(spec, [.. InputKeys]);
            bool fromTask = false;
            if (spec.Find("from") is { } from)
            {
                if (Text(from, "from", 16) != "task")
                {
                    throw new DefinitionFormatException(from.Line, "from is task.");
                }

                fromTask = true;
            }

            string? fallback = spec.Find("default") is { } d ? Text(d, "default", MaxLiteralLength) : null;
            if (fromTask && fallback is not null)
            {
                throw new DefinitionFormatException(spec.Line, $"The input {key.Value} has both from and default.");
            }

            inputs.Add(new WorkflowInput(key.Value, fromTask, fallback));
        }

        return inputs;
    }

    private static List<RawBlock> Blocks(YamlNode node, string what, int depth, State state)
    {
        if (node is not YamlList list || list.Items.Count == 0)
        {
            throw new DefinitionFormatException(node.Line, $"{what} is not a list of blocks.");
        }

        if (depth > MaxDepth)
        {
            throw new DefinitionFormatException(node.Line, $"Blocks are nested more than {MaxDepth} deep.");
        }

        List<RawBlock> blocks = [];
        foreach (YamlNode item in list.Items)
        {
            if (++state.Count > MaxBlocks)
            {
                throw new DefinitionFormatException(item.Line, $"The workflow has more than {MaxBlocks} blocks.");
            }

            if (item is not YamlMap map)
            {
                throw new DefinitionFormatException(item.Line, "A step is not a set of keys and values.");
            }

            string[] kinds = [.. Kinds.Where(kind => map.Find(kind) is not null)];
            if (kinds.Length != 1)
            {
                throw new DefinitionFormatException(map.Line, kinds.Length == 0
                    ? $"A step has none of {string.Join(", ", Kinds)}."
                    : $"A step has more than one of {string.Join(", ", kinds)}.");
            }

            string kind = kinds[0];
            string? id = map.Find("id") is { } idNode ? Id(idNode, state) : null;
            List<RawBlock> steps = [];
            List<RawBlock> otherwise = [];
            if (kind == "run" && map.Find("network") is { } network)
            {
                // Feature 0024, AC-2: only an agent's command can ask for the network, and the user approves each run.
                throw new DefinitionFormatException(network.Line, RunStepNetwork);
            }

            Known(map, [.. StepKeys[kind]]);
            switch (kind)
            {
                case "loop":
                    YamlMap loop = Map(map.Find("loop")!, "loop");
                    Known(loop, [.. InnerKeys["loop"]]);
                    steps = Blocks(Required(loop, "steps"), "The loop's steps", depth + 1, state);
                    break;
                case "if":
                    steps = Blocks(Required(map, "steps"), "The if's steps", depth + 1, state);
                    otherwise = map.Find("else") is { } e ? Blocks(e, "else", depth + 1, state) : [];
                    break;
                default:
                    break;
            }

            if (id is null && kind is "gate" or "run" or "publish")
            {
                throw new DefinitionFormatException(map.Line, $"A {kind} step has no id; later steps read what it returns by its id.");
            }

            RawBlock block = new(map, kind, id, steps, otherwise);
            if (kind == "agent")
            {
                // The agent name is read now so that a generated id can use it.
                Text(map.Find("agent")!, "agent", 64);
            }

            if (kind is "agent" or "report" && id is null)
            {
                state.Unnamed.Add(block);
            }

            blocks.Add(block);
        }

        return blocks;
    }

    private static string Id(YamlNode node, State state)
    {
        string id = Text(node, "id", 64);
        if (!References.StepIdPattern().IsMatch(id))
        {
            throw new DefinitionFormatException(node.Line, $"The id {id} is not lower-case letters, digits, hyphens and underscores.");
        }

        if (References.IsReservedId(id))
        {
            throw new DefinitionFormatException(node.Line, $"The id {id} is reserved: references starting {id}. mean something else.");
        }

        if (StartingCheck.IsOwnId(id))
        {
            // Feature 0023, AC-8: Saffron's own check before the change takes this id.
            throw new DefinitionFormatException(node.Line, $"The id {id} is reserved for Saffron's check before the change.");
        }

        if (!state.Ids.Add(id))
        {
            throw new DefinitionFormatException(node.Line, $"The id {id} is used twice.");
        }

        return id;
    }

    private static List<WorkflowBlock> Build(IReadOnlyList<RawBlock> blocks, State state) => [.. blocks.Select(block => Build(block, state))];

    private static WorkflowBlock Build(RawBlock block, State state)
    {
        YamlMap map = block.Map;
        int line = map.Line;
        switch (block.Kind)
        {
            case "agent":
                {
                    string agent = Text(map.Find("agent")!, "agent", 64);
                    if (!FrontMatter.NamePattern().IsMatch(agent))
                    {
                        throw new DefinitionFormatException(map.Find("agent")!.Line, $"agent names {agent}, which is not an agent's name.");
                    }

                    StepContext context = StepContext.Fresh;
                    YamlNode? contextNode = map.Find("context");
                    YamlNode? alias = map.Find("fresh_each_round");
                    if (contextNode is not null && alias is not null)
                    {
                        throw new DefinitionFormatException(alias.Line, "A step has both context and fresh_each_round; keep context.");
                    }

                    if (contextNode is not null)
                    {
                        context = Text(contextNode, "context", 16) switch
                        {
                            "fresh" => StepContext.Fresh,
                            "continue" => StepContext.Continue,
                            _ => throw new DefinitionFormatException(contextNode.Line, "context is fresh or continue."),
                        };
                    }
                    else if (alias is not null)
                    {
                        context = Boolean(alias, "fresh_each_round") ? StepContext.Fresh : StepContext.Continue;
                    }

                    return new AgentBlock(block.Id ?? block.GivenId!, line, agent, With(map, state), context, Limits(map));
                }

            case "loop":
                {
                    YamlMap loop = (YamlMap)map.Find("loop")!;
                    YamlNode untilNode = Required(loop, "until");
                    Condition until = Condition(untilNode, "until", 1, state);
                    int? rounds = loop.Find("max_rounds") is { } r ? Integer(r, "max_rounds", 1, MaxRounds) : null;
                    OnExhausted exhausted = loop.Find("on_exhausted") is { } o
                        ? Text(o, "on_exhausted", 16) switch
                        {
                            "ask" => OnExhausted.Ask,
                            "fail" => OnExhausted.Fail,
                            "continue" => OnExhausted.Continue,
                            _ => throw new DefinitionFormatException(o.Line, "on_exhausted is ask, fail or continue."),
                        }
                        : OnExhausted.Ask;

                    // Feature 0028, AC-1: on unless the file turns it off.
                    bool stopWhenUnchanged = loop.Find("stop_when_unchanged") is not { } unchanged || Boolean(unchanged, "stop_when_unchanged");
                    return new LoopBlock(block.Id, line, until, rounds, exhausted, Build(block.Steps, state))
                    {
                        UntilText = ConditionText(untilNode),
                        StopWhenUnchanged = stopWhenUnchanged,
                    };
                }

            case "if":
                return new IfBlock(block.Id, line, Condition(map.Find("if")!, "if", 1, state), Build(block.Steps, state), Build(block.Else, state))
                {
                    WhenText = ConditionText(map.Find("if")!),
                };
            case "gate":
                {
                    YamlMap gate = Map(map.Find("gate")!, "gate");
                    Known(gate, [.. InnerKeys["gate"]]);
                    List<Reference> show = [];
                    if (gate.Find("show") is { } shown)
                    {
                        foreach (YamlNode item in Items(shown, "show", MaxShown))
                        {
                            string text = Text(item, "show", 256);
                            Reference reference = References.TryParse(text, out string? problem) is { Kind: ReferenceKind.Step } step
                                ? step
                                : throw new DefinitionFormatException(item.Line, problem ?? $"show names {text}, which is not a step's field such as architect.summary.");
                            state.Uses.Add((reference, item.Line));
                            show.Add(reference);
                        }
                    }

                    List<string> answers = [];
                    if (gate.Find("answers") is { } given)
                    {
                        foreach (YamlNode item in Items(given, "answers", MaxAnswers))
                        {
                            string answer = Text(item, "answers", 32);
                            if (!References.FieldPattern().IsMatch(answer) || answers.Contains(answer, StringComparer.Ordinal))
                            {
                                throw new DefinitionFormatException(item.Line, $"The answer {answer} is not a lower-case word, or is given twice.");
                            }

                            answers.Add(answer);
                        }
                    }

                    return new GateBlock(block.Id!, line, show, answers.Count > 0 ? answers : DefaultAnswers);
                }

            case "run":
                {
                    if (map.Find("with") is { } given)
                    {
                        // Review of stream C, Minor 8: a run step's command is all it is given; a with: would be ignored.
                        throw new DefinitionFormatException(given.Line, "A run step takes no with: its command is all it runs.");
                    }

                    RunBlock run = new(block.Id!, line, Text(map.Find("run")!, "run", MaxCommandLength), []);
                    if (run.Command.StartsWith(RunBlock.ProjectCommandsPrefix, StringComparison.Ordinal) && run.ProjectCommand is null)
                    {
                        // Feature 0016, section 6: a line shaped like a project's command that names none is never run as written.
                        throw new DefinitionFormatException(line, "run names a project command as project.commands.<name>, its name lower-case letters, digits, hyphens and underscores.");
                    }

                    if (map.Find("optional") is { } optional)
                    {
                        // ADR 0064, point 1: only a project's command can be missing, so only a step that names one is optional.
                        if (run.ProjectCommand is null)
                        {
                            throw new DefinitionFormatException(optional.Line, "optional is only for a run step that names a project command, run: project.commands.<name>.");
                        }

                        run = run with { Optional = Boolean(optional, "optional") };
                    }

                    if (map.Find("baseline") is { } baseline)
                    {
                        // Feature 0028, AC-3: checked once every step is built (CheckBaselines), against the file's order.
                        run = run with { Baseline = Text(baseline, "baseline", 64) };
                        state.BaselineLines[run] = baseline.Line;
                    }

                    return run;
                }
            case "report":
                {
                    YamlMap report = Map(map.Find("report")!, "report");
                    Known(report, [.. InnerKeys["report"]]);
                    string from = report.Find("from") is { } f ? Text(f, "from", 16) : "all";
                    if (from != "all")
                    {
                        throw new DefinitionFormatException(report.Find("from")!.Line, "from is all.");
                    }

                    if (report.Find("save_to") is { } saveTo)
                    {
                        // ADR 0063, point 10 (amending 0058, point 8): a report in the working folder, written after the review, would
                        // change the tree the review covered. Refused, not ignored: the file says where the report goes, and it would be wrong.
                        throw new DefinitionFormatException(saveTo.Line, SaveToGone);
                    }

                    return new ReportBlock(block.Id ?? block.GivenId!, line, from) { Headline = report.Find("headline") is { } h ? Headline(h, state) : null };
                }

            case "publish":
                {
                    YamlMap publish = Map(map.Find("publish")!, "publish");
                    Known(publish, [.. InnerKeys["publish"]]);
                    string? bodyFrom = null;
                    int? bodyFromLine = null;
                    bool pullRequest = publish.Find("pull_request") is not null;
                    if (publish.Find("pull_request") is { } pr)
                    {
                        YamlMap request = Map(pr, "pull_request");
                        Known(request, [.. InnerKeys["pull_request"]]);
                        if (request.Find("body_from") is { } b)
                        {
                            // Feature 0035, AC-4: one field of an earlier step's declared output, checked once every step is read.
                            bodyFrom = Text(b, "body_from", 64);
                            bodyFromLine = b.Line;
                            if (References.TryParse(bodyFrom, out _) is not { Kind: ReferenceKind.Step, Fields.Count: 1 })
                            {
                                throw new DefinitionFormatException(b.Line, BodyFromShape);
                            }
                        }
                    }

                    PublishBlock built = new(block.Id!, line, bodyFrom) { PullRequest = pullRequest };
                    if (bodyFromLine is int at)
                    {
                        state.BodyFromLines[built] = at;
                    }

                    return built;
                }

            default:
                {
                    string workflow = Text(map.Find("call")!, "call", 64);
                    if (!FrontMatter.NamePattern().IsMatch(workflow))
                    {
                        throw new DefinitionFormatException(line, $"call names {workflow}, which is not a workflow's file name.");
                    }

                    return new CallBlock(block.Id, line, workflow, With(map, state));
                }
        }
    }

    /// <summary>
    /// Feature 0028, AC-3: a run step's <c>baseline:</c> names a run step before it in file order, or, for a step that runs the
    /// project's check, Saffron's own check before the change, which runs first whenever the project has one.
    /// </summary>
    private static void CheckBaselines(IReadOnlyList<WorkflowBlock> steps, State state)
    {
        HashSet<string> earlier = new(StringComparer.Ordinal);
        foreach (WorkflowBlock block in new WorkflowDefinition(string.Empty, string.Empty, null, [], steps).AllBlocks())
        {
            if (block is not RunBlock run)
            {
                continue;
            }

            if (run.Baseline is string named
                && !earlier.Contains(named)
                && !(named == StartingCheck.StepId && run.ProjectCommand == StartingCheck.Command))
            {
                throw new DefinitionFormatException(state.BaselineLines.GetValueOrDefault(run, run.Line), $"baseline names {named}, which is not an earlier run step.");
            }

            earlier.Add(run.StepId);
        }
    }

    /// <summary>The problem for a <c>body_from</c> that is not one field of a step (feature 0035, AC-4).</summary>
    public const string BodyFromShape = "body_from is one field of an earlier step, such as developer.summary.";

    /// <summary>
    /// Feature 0035, AC-4: a publish step's <c>pull_request: body_from:</c> names a step before it in file order. Whether that
    /// step returns the field is checked once its agent is known (<see cref="WorkflowSupport.BodyFromProblem"/>).
    /// </summary>
    private static void CheckBodyFrom(IReadOnlyList<WorkflowBlock> steps, State state)
    {
        HashSet<string> earlier = new(StringComparer.Ordinal);
        foreach (WorkflowBlock block in new WorkflowDefinition(string.Empty, string.Empty, null, [], steps).AllBlocks())
        {
            if (block is PublishBlock { BodyFrom: string bodyFrom } publish
                && References.TryParse(bodyFrom, out _) is { Name: string named } && !earlier.Contains(named))
            {
                throw new DefinitionFormatException(state.BodyFromLines.GetValueOrDefault(publish, publish.Line), $"body_from names {named}, which is not a step before this one.");
            }

            if (block.Id is string id)
            {
                earlier.Add(id);
            }
        }
    }

    private static List<WithEntry> With(YamlMap map, State state)
    {
        if (map.Find("with") is not { } node)
        {
            return [];
        }

        YamlMap with = Map(node, "with");
        if (with.Entries.Count > MaxWith)
        {
            throw new DefinitionFormatException(with.Line, $"with has more than {MaxWith} entries.");
        }

        List<WithEntry> entries = [];
        foreach ((YamlScalar key, YamlNode value) in with.Entries)
        {
            if (!References.FieldPattern().IsMatch(key.Value))
            {
                throw new DefinitionFormatException(key.Line, $"The name {key.Value} in with is not lower-case letters, digits and underscores.");
            }

            entries.Add(new WithEntry(key.Value, Value(value, state, nested: false)));
        }

        return entries;
    }

    private static WithValue Value(YamlNode node, State state, bool nested)
    {
        if (node is YamlList list)
        {
            if (nested)
            {
                throw new DefinitionFormatException(node.Line, "A list in with holds values, not lists.");
            }

            return new WithList([.. Items(list, "A list in with", MaxWith).Select(item => Value(item, state, nested: true))]);
        }

        string text = Text(node, "A value in with", MaxLiteralLength);
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            return new WithLiteral(text[1..^1]);
        }

        Reference? reference = References.TryParse(text, out string? problem);
        if (problem is not null)
        {
            throw new DefinitionFormatException(node.Line, problem);
        }

        if (reference is null)
        {
            return new WithLiteral(text);
        }

        state.Uses.Add((reference, node.Line));
        return new WithReference(reference);
    }

    private static Condition Condition(YamlNode node, string what, int depth, State state)
    {
        if (node is YamlScalar scalar)
        {
            Condition condition;
            try
            {
                condition = ConditionParser.Parse(scalar.Value);
            }
            catch (FormatException failure)
            {
                throw new DefinitionFormatException(node.Line, $"{what}: {failure.Message}", failure);
            }

            Note(condition, node.Line, state);
            return condition;
        }

        if (depth > MaxConditionDepth)
        {
            throw new DefinitionFormatException(node.Line, $"Conditions are nested more than {MaxConditionDepth} deep.");
        }

        if (node is not YamlMap map || map.Entries.Count != 1 || !ConditionJoins.Contains(map.Entries[0].Key.Value, StringComparer.Ordinal))
        {
            throw new DefinitionFormatException(node.Line, $"{what} is a condition, or all: or any: with a list of conditions.");
        }

        string join = map.Entries[0].Key.Value;
        List<Condition> parts = [.. Items(map.Entries[0].Value, join, MaxConditions).Select(item => Condition(item, join, depth + 1, state))];
        return join == AllJoin ? new AllCondition(parts) : new AnyCondition(parts);
    }

    /// <summary>
    /// A condition as written (feature 0018, AC-1): a one-line condition as it is; <c>all:</c> and <c>any:</c>, which have no
    /// one line, their parts joined by "and" or "or", a nested list in brackets. Called once the condition has parsed.
    /// </summary>
    private static string ConditionText(YamlNode node, bool nested = false)
    {
        if (node is YamlScalar scalar)
        {
            return scalar.Value.Trim();
        }

        KeyValuePair<YamlScalar, YamlNode> entry = ((YamlMap)node).Entries[0];
        IEnumerable<YamlNode> parts = entry.Value is YamlList list ? list.Items : [entry.Value];
        string joined = string.Join(entry.Key.Value == AllJoin ? " and " : " or ", parts.Select(part => ConditionText(part, nested: true)));
        return nested ? "(" + joined + ")" : joined;
    }

    private static void Note(Condition condition, int line, State state)
    {
        switch (condition)
        {
            case CompareCondition compare:
                state.Uses.Add((compare.Reference, line));
                break;
            case InCondition contains:
                state.Uses.Add((contains.Reference, line));
                break;
            case SkippedCondition skipped:
                state.Skips.Add((skipped.StepId, line));
                break;
            default:
                break;
        }
    }

    private static StepLimits? Limits(YamlMap map)
    {
        if (map.Find("limits") is not { } node)
        {
            return null;
        }

        YamlMap limits = Map(node, "limits");
        Known(limits, [.. InnerKeys["limits"]]);
        int? turns = limits.Find("turns") is { } t ? Integer(t, "turns", 1, MaxTurns) : null;
        decimal? budget = null;
        if (limits.Find("budget_usd") is { } b)
        {
            string text = Text(b, "budget_usd", 16);
            if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) || value <= 0 || value > 1000)
            {
                throw new DefinitionFormatException(b.Line, "budget_usd is a number above 0 and at most 1000.");
            }

            budget = value;
        }

        return new StepLimits(turns, budget);
    }

    /// <summary>
    /// A report's <c>headline:</c> (infosec's final review of 4c, M-1): its title, and the one step field whose last value it
    /// names. The title is shown as written, so a character that draws as nothing or moves its neighbours is refused.
    /// </summary>
    private static ReportHeadline Headline(YamlNode node, State state)
    {
        YamlMap headline = Map(node, "headline");
        Known(headline, [.. InnerKeys["headline"]]);
        YamlNode titleNode = Required(headline, "title");
        string title = Text(titleNode, "title", MaxHeadlineTitleLength);
        if (!string.Equals(HiddenCharacters.Replace(title), title, StringComparison.Ordinal))
        {
            throw new DefinitionFormatException(titleNode.Line, "title has a character that draws as nothing or moves its neighbours.");
        }

        YamlNode fieldNode = Required(headline, "field");
        string text = Text(fieldNode, "field", 256);
        Reference field = References.TryParse(text, out _) is { Kind: ReferenceKind.Step, Fields.Count: 1 } step
            ? step
            : throw new DefinitionFormatException(fieldNode.Line, "headline's field is one field of a step, such as infosec.verdict.");
        state.Uses.Add((field, fieldNode.Line));
        return new ReportHeadline(title, field);
    }

    private static int Integer(YamlNode node, string what, int min, int max)
    {
        string text = Text(node, what, 8);
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= min && value <= max
            ? value
            : throw new DefinitionFormatException(node.Line, string.Create(CultureInfo.InvariantCulture, $"{what} is a whole number from {min} to {max}."));
    }

    private static bool Boolean(YamlNode node, string what) => Text(node, what, 8) switch
    {
        "true" => true,
        "false" => false,
        _ => throw new DefinitionFormatException(node.Line, $"{what} is true or false."),
    };

    private static YamlNode Required(YamlMap map, string key) =>
        map.Find(key) ?? throw new DefinitionFormatException(map.Line, $"{key} is missing.");

    private static YamlMap Map(YamlNode node, string what) =>
        node as YamlMap ?? throw new DefinitionFormatException(node.Line, $"{what} is not a set of keys and values.");

    private static IReadOnlyList<YamlNode> Items(YamlNode node, string what, int max)
    {
        if (node is not YamlList list || list.Items.Count == 0)
        {
            throw new DefinitionFormatException(node.Line, $"{what} is not a list.");
        }

        return list.Items.Count > max
            ? throw new DefinitionFormatException(node.Line, $"{what} has more than {max} entries.")
            : list.Items;
    }

    private static void Known(YamlMap map, params string[] keys)
    {
        foreach (KeyValuePair<YamlScalar, YamlNode> entry in map.Entries)
        {
            if (!keys.Contains(entry.Key.Value, StringComparer.Ordinal))
            {
                throw new DefinitionFormatException(entry.Key.Line, $"Unknown key {entry.Key.Value}.");
            }
        }
    }

    private static string Text(YamlNode node, string what, int maxLength)
    {
        if (node is not YamlScalar scalar)
        {
            throw new DefinitionFormatException(node.Line, $"{what} is not a value.");
        }

        string text = scalar.Value;
        if (text.Contains('\n', StringComparison.Ordinal) || text.Contains('\r', StringComparison.Ordinal))
        {
            throw new DefinitionFormatException(node.Line, $"{what} is more than one line.");
        }

        if (text.Any(char.IsControl))
        {
            throw new DefinitionFormatException(node.Line, $"{what} has a control character.");
        }

        return text.Length > maxLength
            ? throw new DefinitionFormatException(node.Line, string.Create(CultureInfo.InvariantCulture, $"{what} is longer than {maxLength:N0} characters."))
            : text;
    }
}

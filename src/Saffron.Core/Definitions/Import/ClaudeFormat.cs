using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Core.Definitions.Import;

/// <summary>An agent converted to Saffron's format (feature 0009, section 2), as written and with Saffron's rewrite.</summary>
/// <param name="ConflictLines">The lines of the source body that conflict with Saffron (section 5).</param>
internal sealed record ConvertedAgent(string Name, string Plain, string Rewritten, int ConflictLines, IReadOnlyList<ImportNotice> Notices);

/// <summary>
/// The Claude-format adapter (feature 0009, sections 2, 4 and 5): reads another tool's agent and skill files and writes
/// Saffron's. Pure; the planner reads the bytes. The only place the other format's keys and tool names appear.
/// </summary>
internal static partial class ClaudeFormat
{
    /// <summary>The skill the shared files become (section 3).</summary>
    public const string SharedSkill = "engineering-rules";

    /// <summary>Agents that drive other agents: not imported (the plan; slice 4's workflows do this).</summary>
    public static IReadOnlyList<string> Orchestrators { get; } = ["create-feature", "jira-feature"];

    /// <summary>The shared files beside the agents (section 1): one file and two folders.</summary>
    public const string RulesFile = "RULES.md";

    public static IReadOnlyList<string> SharedFolders { get; } = ["rules", "templates"];

    /// <summary>Saffron's fixed note, added by the rewrite at the top of a file with a conflicting line (section 5).</summary>
    public const string InSaffronNote =
        "> **In Saffron.** These instructions were written for another tool. Saffron keeps your changes uncommitted in your\n"
        + "> working folder and, after the user approves, commits, pushes and opens pull requests itself. Do not create branches,\n"
        + "> commit, push or open pull requests, and do not use a GitHub MCP server; where these instructions say to, stop\n"
        + "> there and say so in your summary. Where they compare with `<base>...HEAD`, compare with `HEAD`.";

    private const string BaseRange = "<base>...HEAD";

    private static readonly Dictionary<string, string> ToolNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Read"] = "Read",
        ["Grep"] = "Grep",
        ["Glob"] = "Glob",
        ["Edit"] = "Edit",
        ["MultiEdit"] = "Edit",
        ["Write"] = "Write",
        ["Bash"] = "Bash",
    };

    /// <summary>The same map for <c>disallowedTools</c>, whatever the case: a restriction is never lost to spelling.</summary>
    private static readonly Dictionary<string, string> ForbiddenNames = new Dictionary<string, string>(ToolNames, StringComparer.OrdinalIgnoreCase);

    /// <summary>The role table (section 2, G14): an agent's <c>returns:</c> block by its name, as YAML lines under <c>returns:</c>.</summary>
    private static readonly Dictionary<string, string> Roles = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["architect"] = """
              summary: { type: text }
              needs_proposal: { type: boolean }
              proposal: { type: paths }
              has_ui: { type: boolean }
              privacy_pia: { type: one_of, values: [not_needed, updated, new] }
            """,
        ["developer"] = """
              summary: { type: text }
              files_changed: { type: paths }
              tests: { type: one_of, values: [passed, failed, not_run] }
              touches_security: { type: boolean }
              pr_draft: { type: paths }
            """,
        ["reviewer"] = """
              verdict: { type: one_of, values: [pass, pass_with_comments, block] }
              summary: { type: text }
              findings:
                type: objects
                fields:
                  severity: { type: one_of, values: [blocker, major, minor, nit] }
                  where: { type: text }
                  finding: { type: text }
            """,
        ["infosec"] = """
              verdict: { type: one_of, values: [approved, requires_changes, approved_with_exception] }
              summary: { type: text }
              findings:
                type: objects
                fields:
                  severity: { type: one_of, values: [critical, high, medium, low, info] }
                  where: { type: text }
                  finding: { type: text }
              exceptions: { type: list }
            """,
        ["decision-log"] = """
              summary: { type: text }
              adrs: { type: paths }
            """,
        ["design"] = """
              summary: { type: text }
              plan: { type: paths }
            """,
    };

    /// <summary>The tools that change nothing: all an agent that only plans keeps.</summary>
    private static readonly string[] ReadOnlyTools = ["Read", "Grep", "Glob"];

    private static readonly JavaScriptEncoder Readable = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>
    /// Converts one Claude-format agent. Throws <see cref="DefinitionFormatException"/> when it cannot be: its front matter,
    /// a name that is not Saffron's, or a result that Saffron's own parser refuses (AC-2).
    /// </summary>
    /// <param name="sharedSkill">Whether <c>engineering-rules</c> is imported, so the agent carries it and links reach it.</param>
    /// <param name="models">The model aliases the provider lists.</param>
    public static ConvertedAgent ConvertAgent(IYamlReader yaml, string fileName, string text, bool sharedSkill, IReadOnlyCollection<string> models)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(models);
        FrontMatter front = FrontMatter.Parse(new LooseFrontMatterReader(yaml), text);
        string name = front.RequiredText("name", 64);
        AgentParser.CheckName(name, front.LineOf("name"), Path.GetFileNameWithoutExtension(fileName), "file");
        List<ImportNotice> notices = [];
        string description = Description(front, name, notices);

        List<string> tools;
        if (front.Value("tools") is YamlNode toolsNode)
        {
            List<string> leftOut = [];
            HashSet<string> mapped = new(StringComparer.Ordinal);
            foreach (string tool in ToolList(toolsNode))
            {
                if (ToolNames.TryGetValue(tool, out string? saffron))
                {
                    mapped.Add(saffron);
                }
                else if (!leftOut.Contains(tool, StringComparer.Ordinal))
                {
                    leftOut.Add(tool);
                }
            }

            tools = [.. ScratchpadPolicy.Tools.Where(mapped.Contains)];
            if (leftOut.Count > 0)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.ToolsLeftOut, name, string.Join(", ", leftOut)));
            }
        }
        else
        {
            tools = [.. ScratchpadPolicy.Tools];
        }

        // Keys that narrow what the agent may do are honoured, never widened (infosec 3c, M-1): a tool the source forbids,
        // and every tool that changes files when it plans only.
        HashSet<string> forbidden = new(StringComparer.Ordinal);
        if (front.Value("disallowedTools") is YamlNode disallowed)
        {
            // ToolList keeps only plain items; a nested list or map here would otherwise drop a restriction (review 3c, minor 1).
            if (disallowed is YamlList { Items: var items } && items.FirstOrDefault(item => item is not YamlScalar) is YamlNode nested)
            {
                throw new DefinitionFormatException(FrontMatter.FileLine(nested), "disallowedTools has an entry that is not a tool name.");
            }

            foreach (string entry in ToolList(disallowed))
            {
                forbidden.Add(ForbiddenTool(entry, disallowed));
            }
        }

        if (front.Value("permissionMode") is YamlScalar { Value: { } mode } && mode.Trim() == "plan")
        {
            forbidden.UnionWith(tools.Where(tool => !ReadOnlyTools.Contains(tool)));
        }

        string[] narrowed = [.. tools.Where(forbidden.Contains)];
        if (narrowed.Length > 0)
        {
            tools.RemoveAll(forbidden.Contains);
            notices.Add(new ImportNotice(ImportNoticeKind.ToolsNarrowed, name, string.Join(", ", narrowed)));
        }

        string? model = null;
        if (front.Value("model") is YamlScalar { Value: { } written } && written.Trim() is { Length: > 0 } alias && alias != "inherit")
        {
            if (models.Contains(alias, StringComparer.Ordinal))
            {
                model = alias;
            }
            else
            {
                notices.Add(new ImportNotice(ImportNoticeKind.ModelLeftOut, name, alias.Length > 64 ? alias[..64] : alias));
            }
        }

        if (!Roles.TryGetValue(name, out string? returns))
        {
            notices.Add(new ImportNotice(ImportNoticeKind.SummaryOnly, name));
        }

        // A skill is read with Read, and Read is never added (it would widen a disallowedTools: Read): an agent without it is
        // written without the shared skill, so what is written loads (review of the 0001 fixes, item 1; AC-2).
        bool carriesSkill = sharedSkill && AgentParser.CanReadSkills(tools);
        if (sharedSkill && !carriesSkill)
        {
            notices.Add(new ImportNotice(ImportNoticeKind.SharedSkillLeftOut, name));
        }

        // Feature 0032, AC-3 (ADR 0073, point 2): written as it is, Read never added; the preview says it won't load until then.
        if (AgentParser.WritesWithoutRead(tools))
        {
            notices.Add(new ImportNotice(ImportNoticeKind.WritesWithoutRead, name));
        }

        string body = front.Body;
        (string linked, int notBrought) = RewriteLinks(body, carriesSkill);
        if (notBrought > 0)
        {
            notices.Add(new ImportNotice(ImportNoticeKind.LinksNotBrought, name, notBrought.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        int conflicts = CountConflicts(body);
        StringBuilder head = new();
        head.Append("---\nname: ").Append(name).Append("\ndescription: ").Append(Quoted(description))
            .Append("\ntools: [").Append(string.Join(", ", tools)).Append(']');
        if (model is not null)
        {
            head.Append("\nmodel: ").Append(Quoted(model));
        }

        if (carriesSkill)
        {
            head.Append("\nskills: [").Append(SharedSkill).Append(']');
        }

        if (returns is not null)
        {
            head.Append("\nreturns:\n").Append(returns.TrimEnd('\n'));
        }

        head.Append("\n---\n\n");
        string plain = head + linked.TrimEnd('\n') + "\n";
        string rewritten = conflicts > 0 ? head + InSaffronNote + "\n\n" + RewriteRange(linked).TrimEnd('\n') + "\n" : plain;

        // AC-2: what is written parses; an agent that writes without Read is written as it is (feature 0032). A conversion
        // Saffron's own parser refuses is a problem with the source.
        AgentParser.CheckSkillsReadable(AgentParser.Parse(yaml, name + ".md", plain));
        AgentParser.CheckSkillsReadable(AgentParser.Parse(yaml, name + ".md", rewritten));
        return new ConvertedAgent(name, plain, rewritten, conflicts, notices);
    }

    /// <summary>
    /// A skill's <c>SKILL.md</c> in Saffron's format: its name and description, other keys left out, the body kept (with
    /// the note when <paramref name="note"/>). Throws <see cref="DefinitionFormatException"/>.
    /// </summary>
    public static string ConvertSkillFile(IYamlReader yaml, string folderName, string text, bool note)
    {
        FrontMatter front = FrontMatter.Parse(new LooseFrontMatterReader(yaml), text);
        string name = front.RequiredText("name", 64);
        AgentParser.CheckName(name, front.LineOf("name"), folderName, "folder");
        string description = Description(front, name, []);
        return SkillFile(name, description, note ? InSaffronNote + "\n\n" + RewriteRange(front.Body) : front.Body);
    }

    /// <summary>The <c>SKILL.md</c> Saffron writes for the shared files (section 3).</summary>
    public static string SharedSkillFile(bool note) => SkillFile(
        SharedSkill,
        "The shared engineering rules the imported agents follow (RULES.md, the stack overlays in rules/, templates/).",
        (note ? InSaffronNote + "\n\n" : string.Empty)
        + "These are the rules your instructions point to. A link written `engineering-rules/<file>` in your instructions is the\n"
        + "file of that name in this folder: RULES.md, rules/<stack>.md, templates/...");

    private static string SkillFile(string name, string description, string body) =>
        $"---\nname: {name}\ndescription: {Quoted(description)}\n---\n\n{body.TrimEnd('\n')}\n";

    /// <summary>The lines of <paramref name="text"/> that conflict with Saffron (section 5).</summary>
    public static int CountConflicts(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int count = 0;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (ConflictPattern().IsMatch(line))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Every <c>&lt;base&gt;...HEAD</c> as <c>HEAD</c>: the thread's changes are uncommitted in its folder.</summary>
    public static string RewriteRange(string text) => text.Replace(BaseRange, "HEAD", StringComparison.Ordinal);

    /// <summary>
    /// Links to the shared files rewritten to the skill (section 4, G15); the count of other relative links, which are kept
    /// (AC-4). A link with a title (<c>[a](b.md "c")</c>) is read like one without, its title kept. Relative is any target
    /// that is not an address with a scheme (<c>https:</c>, <c>mailto:</c>), an anchor in the same file, or an absolute path.
    /// </summary>
    public static (string Text, int NotBrought) RewriteLinks(string body, bool sharedSkill)
    {
        ArgumentNullException.ThrowIfNull(body);
        int notBrought = 0;
        string rewritten = LinkPattern().Replace(body, match =>
        {
            string target = match.Groups["target"].Value;
            string title = match.Groups["title"].Value;
            if (sharedSkill && IsShared(target))
            {
                return $"]({SharedSkill}/{target[3..]}{title})";
            }

            if (IsRelative(target))
            {
                notBrought++;
            }

            return match.Value;
        });
        return (rewritten, notBrought);
    }

    private static bool IsRelative(string target) =>
        !target.StartsWith('#') && !target.StartsWith('/') && !target.StartsWith('~') && !LinkScheme().IsMatch(target);

    private static bool IsShared(string target)
    {
        string path = target.Split('#')[0];
        return path == "../" + RulesFile || SharedFolders.Any(folder => path == $"../{folder}/" || path.StartsWith($"../{folder}/", StringComparison.Ordinal));
    }

    /// <summary>The description on one line, cut at a sentence end when longer than Saffron's limit.</summary>
    private static string Description(FrontMatter front, string name, List<ImportNotice> notices)
    {
        YamlNode node = front.Value("description") ?? throw new DefinitionFormatException(1, "The front matter has no description.");
        if (node is not YamlScalar scalar || string.IsNullOrWhiteSpace(scalar.Value))
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(node), "description is not a value.");
        }

        string description = WhitespaceRun().Replace(scalar.Value.Trim(), " ");
        if (description.Any(char.IsControl))
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(node), "description has a control character.");
        }

        if (description.Length > AgentParser.MaxDescriptionLength)
        {
            // Never half of a surrogate pair at the cut (infosec L-2, 2026-12-07).
            int cutAt = char.IsHighSurrogate(description[AgentParser.MaxDescriptionLength - 1]) ? AgentParser.MaxDescriptionLength - 1 : AgentParser.MaxDescriptionLength;
            string head = description[..cutAt];
            int end = head.LastIndexOf(". ", StringComparison.Ordinal);
            description = end > 0 ? head[..(end + 1)] : head.TrimEnd();
            // The limit travels with the notice, so the preview names it from the constant (DQ-107).
            notices.Add(new ImportNotice(ImportNoticeKind.DescriptionShortened, name, AgentParser.MaxDescriptionLength.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return description;
    }

    /// <summary>
    /// The Saffron tool one <c>disallowedTools</c> entry forbids, failing closed (review 0001, 3c M-1): a rule on part of a
    /// tool (a name followed by a pattern in brackets) forbids all of it, the name is matched whatever its case, and an entry that is not a
    /// tool name at all refuses the agent rather than dropping a restriction.
    /// </summary>
    private static string ForbiddenTool(string entry, YamlNode node)
    {
        Match match = ForbiddenEntry().Match(entry);
        if (!match.Success)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(node), "disallowedTools has an entry that is not a tool name.");
        }

        string tool = match.Groups["tool"].Value;
        return ForbiddenNames.TryGetValue(tool, out string? saffron) ? saffron : tool;
    }

    /// <summary>Claude's <c>tools:</c>: <c>A, B</c> as one value, or a list.</summary>
    private static IEnumerable<string> ToolList(YamlNode node) => node switch
    {
        YamlScalar scalar => scalar.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        YamlList list => list.Items.OfType<YamlScalar>().Select(item => item.Value.Trim()).Where(item => item.Length > 0),
        _ => throw new DefinitionFormatException(FrontMatter.FileLine(node), "tools is not a list."),
    };

    /// <summary>A YAML double-quoted value; JSON's string escapes are YAML's.</summary>
    private static string Quoted(string value)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Encoder = Readable }))
        {
            writer.WriteStringValue(value);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    [GeneratedRegex(@"^(?<tool>[A-Za-z][A-Za-z0-9_]*)(?:\([^()]*\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenEntry();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)(?<title>\s+""[^""]*"")?\)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkPattern();

    /// <summary>An address's scheme, as <c>https:</c> or <c>mailto:</c>: a link with one is not to a file beside the agent.</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex LinkScheme();

    /// <summary>Section 5's list. Narrow on purpose: it matches what instructs an agent to branch, commit, push or open a pull request.</summary>
    [GeneratedRegex(
        @"\bgit\s+(?:commit|push)\b|\bgit\s+checkout\s+-b\b|\bgit\s+switch\s+-c\b|\bgh\s+pr\b|<base>\.\.\.HEAD|\bGitHub\s+MCP\s+server\b"
        + @"|\bpush\s+(?:and|or)\s+open\b|\bopen\s+an?\s+(?:PR|pull\s+request)\b|\bcreate\s+(?:a\s+|the\s+)?(?:feature\s+)?branch(?:es)?\b|\bsame\s+commit\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConflictPattern();
}

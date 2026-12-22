using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Threads;

/// <summary>
/// The Agents and skills destination's files (feature 0010): list a place's definitions, open one as text, and save it
/// only when Saffron's parser loads it, never through a link and never over a change made on disk since it was opened.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string NewAgentName = "new-agent";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const string NewAgentTemplate = """
        ---
        name: NAME
        description: What this agent is for, in one line.
        tools: [Read, Grep, Glob]
        returns:
          summary: { type: text }
        ---

        The agent's instructions, in Markdown.
        """;

    public Task<DefinitionCatalog> ListDefinitionsAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        return Task.Run(
            async () =>
            {
                List<DefinitionRoot> roots = Roots(place);
                IReadOnlyList<AgentListing> listed = await Definitions.ListAgentsAsync(roots, cancellationToken).ConfigureAwait(false);
                List<DefinitionRow> agents = [.. listed.Select(listing => new DefinitionRow(
                    new DefinitionRef(DefinitionKind.Agent, listing.Name, OriginOf(listing.Root)),
                    listing.State == AgentListingState.Ready ? listing.Model : null,
                    listing.State switch
                    {
                        AgentListingState.Hidden => AgentHidden(listing, listed),
                        AgentListingState.Problem => listing.Problem?.ToString() ?? "The file cannot be used.",
                        _ => null,
                    },
                    listing.State == AgentListingState.Hidden))];
                List<DefinitionRow> skills = [];
                HashSet<string> seen = new(StringComparer.Ordinal);
                // Saffron's own root, read-only, after home (ADR 0062, points 1 and 6): a project's or home skill of the same name hides it.
                HashSet<string> atHome = [.. roots.Where(root => root.Kind == DefinitionRootKind.Home).SelectMany(root => SafeSkillNames(root.Path))];
                HashSet<string> inProject = [.. roots.Where(root => root.Kind == DefinitionRootKind.Project).SelectMany(root => SafeSkillNames(root.Path))];
                foreach (DefinitionRoot root in roots)
                {
                    foreach (string name in SafeSkillNames(root.Path))
                    {
                        bool hidden = !seen.Add(name);
                        string? reason = !hidden ? null
                            : root.Kind == DefinitionRootKind.Saffron ? ShippedSkillHidden(atHome.Contains(name), inProject.Contains(name), name)
                            : "Hidden by this project's skill of the same name.";
                        skills.Add(new DefinitionRow(new DefinitionRef(DefinitionKind.Skill, name, OriginOf(root.Kind)), null, reason, hidden));
                    }
                }

                string? project = place is ProjectSource { ProjectId: var id } && projects.Find(id) is { } record ? record.Name : null;
                return new DefinitionCatalog(project, agents, skills);
            },
            CancellationToken.None);
    }

    public Task<DefinitionDocument?> ReadDefinitionAsync(ThreadSource place, DefinitionRef definition, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(definition);
        return Task.Run(
            async () =>
            {
                if (FileOf(place, definition) is not (string root, string file) || DefinitionStore.HasLinkFrom(root, file) || !File.Exists(file)
                    || Path.GetDirectoryName(file) is not string parent || FolderPaths.Resolved(parent) is not string inside)
                {
                    return null;
                }

                try
                {
                    // Opened only inside its real folder, as an agent is loaded for a thread (infosec re-check of 3e step 2, L-2).
                    byte[] bytes = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileOpener, inside: inside).ConfigureAwait(false);
                    string text = DefinitionStore.Decode(bytes);
                    DefinitionFormatException? refused = RefusalOf(definition, text);
                    return new DefinitionDocument(
                        definition, Shown(definition), text, DefinitionStore.Hash(bytes), ProblemOf(definition, refused),
                        definition.Kind == DefinitionKind.Skill ? SkillParser.FileName : null, refused?.Line);
                }
                catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            },
            CancellationToken.None);
    }

    public Task<DefinitionSaveResult> SaveDefinitionAsync(ThreadSource place, DefinitionRef definition, string text, string version, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(text);
        return Task.Run(
            async () =>
            {
                DefinitionSaveResult result = await SaveCoreAsync(place, definition, text, version, cancellationToken).ConfigureAwait(false);
                if (result is DefinitionNotSaved refused)
                {
                    DefinitionRefused(logger, refused.Reason);
                }
                else
                {
                    DefinitionSavedLog(logger, definition.Kind);
                }

                return result;
            },
            CancellationToken.None);
    }

    public Task<DefinitionSaveResult> NewAgentAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        return CountRefusalAsync(Task.Run(
            async () =>
            {
                if (ImportRoot(place) is not (string root, ImportTarget target, _))
                {
                    return (DefinitionSaveResult)new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }

                using IDisposable? lease = await HoldProjectAsync(target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject, root, cancellationToken).ConfigureAwait(false);
                if (!CanWrite(root))
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }

                string name = NewAgentName;
                for (int index = 2; File.Exists(ImportWriter.AgentTarget(root, name)) || DefinitionStore.IsLink(ImportWriter.AgentTarget(root, name)); index++)
                {
                    name = $"{NewAgentName}-{index}";
                }

                try
                {
                    Directory.CreateDirectory(root);
                    string version = ImportWriter.WriteAgent(root, name, replace: false, bytes: Encoding.UTF8.GetBytes(NewAgentTemplate.Replace("name: NAME", "name: " + name, StringComparison.Ordinal) + "\n"));
                    DefinitionSavedLog(logger, DefinitionKind.Agent);
                    return new DefinitionSaved(new DefinitionRef(DefinitionKind.Agent, name, target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject), version);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }
            },
            CancellationToken.None));
    }

    /// <summary>A new agent or skill that is not made is counted by its reason only, as a refused save is (AC-9, review 0001 3d n2).</summary>
    private async Task<DefinitionSaveResult> CountRefusalAsync(Task<DefinitionSaveResult> making)
    {
        DefinitionSaveResult result = await making.ConfigureAwait(false);
        if (result is DefinitionNotSaved refused)
        {
            DefinitionRefused(logger, refused.Reason);
        }

        return result;
    }

    private async Task<DefinitionSaveResult> SaveCoreAsync(ThreadSource place, DefinitionRef definition, string text, string version, CancellationToken cancellationToken)
    {
        if (definition.Kind == DefinitionKind.Skill)
        {
            // A skill's SKILL.md is one of its files: the same save, within the skill's whole budget (feature 0011).
            return await SaveSkillFileCoreAsync(place, definition, SkillParser.FileName, text, version, cancellationToken).ConfigureAwait(false);
        }

        if (FileOf(place, definition) is not (string root, string file))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        byte[] bytes;
        try
        {
            // Strict: a lone surrogate is refused, so the bytes written are exactly the text parsed (infosec 3d, I-4).
            bytes = StrictUtf8.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The text has a character that cannot be saved as UTF-8.");
        }

        if (bytes.Length > DefinitionStore.MaxAgentBytes)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"The file is larger than {DefinitionStore.MaxAgentBytes / 1024} KiB.");
        }

        if (RefusalOf(definition, text) is DefinitionFormatException problem)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, problem.Message, problem.Line);
        }

        // No command runs in the project from the link check to the move: 3d's save shares 3e's race (infosec 3e, M-1 (a)).
        using IDisposable? lease = await HoldProjectAsync(definition.Origin, root, cancellationToken).ConfigureAwait(false);
        if (!CanWrite(root) || DefinitionStore.HasLinkFrom(root, file)
            || FolderPaths.Resolved(Path.Combine(root, DefinitionStore.AgentsFolder)) is not string agents)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        if (!File.Exists(file))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        try
        {
            byte[] current = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileOpener, inside: agents).ConfigureAwait(false);
            if (DefinitionStore.Hash(current) != version)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);
            }

            string name = ParseAgent(definition, text).Name;
            string target = ImportWriter.AgentTarget(root, name);
            if (name != definition.Name && (File.Exists(target) || DefinitionStore.IsLink(target)))
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);
            }

            string saved = ImportWriter.WriteAgent(root, name, bytes, replace: name == definition.Name, inside: agents);
            if (name != definition.Name)
            {
                // The old file goes only if it is still what was opened; a failure to remove it does not undo the save (infosec 3d, L-4).
                try
                {
                    byte[] old = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileOpener).ConfigureAwait(false);
                    if (DefinitionStore.Hash(old) == version && !DefinitionStore.HasLinkFrom(root, file))
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
                {
                }
            }

            return new DefinitionSaved(definition with { Name = name }, saved);
        }
        catch (DefinitionFormatException refused)
        {
            // The parser's own reason, never "cannot be written" (infosec 3d, L-4).
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, refused.Message, refused.Line);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }
    }

    /// <summary>
    /// Why Saffron's own parser refuses <paramref name="text"/>, with its line; null when it loads. An agent may be renamed
    /// by its <c>name:</c> (the file follows), so its name is checked against itself; a skill's must stay its folder's.
    /// </summary>
    private static string? ProblemOf(DefinitionRef definition, DefinitionFormatException? refused) =>
        refused is { } problem ? new DefinitionProblem(Path.GetFileName(Shown(definition)), problem.Line, problem.Message).ToString() : null;

    /// <summary>The parser's refusal of <paramref name="text"/>, with its line; null when it loads.</summary>
    private DefinitionFormatException? RefusalOf(DefinitionRef definition, string text)
    {
        try
        {
            if (definition.Kind == DefinitionKind.Agent)
            {
                ParseAgent(definition, text);
            }
            else
            {
                SkillParser.Parse(yaml, definition.Name, text);
            }

            return null;
        }
        catch (DefinitionFormatException problem)
        {
            return problem;
        }
    }

    /// <summary>The one parse of an agent's text that both the check and the save use (infosec 3d, I-1).</summary>
    private AgentDefinition ParseAgent(DefinitionRef definition, string text) =>
        AgentParser.Parse(yaml, (AgentNameIn(text) ?? definition.Name) + ".md", text);

    /// <summary>The <c>name:</c> an agent's text gives, when it is a name Saffron accepts; null otherwise (the parser then says why).</summary>
    private static string? AgentNameIn(string text)
    {
        foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Skip(1))
        {
            if (line.TrimEnd() == "---")
            {
                break;
            }

            if (line.StartsWith("name:", StringComparison.Ordinal) && line[5..].Trim().Trim('"', '\'') is { } name && FrontMatter.NamePattern().IsMatch(name))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// Why a shipped skill's row is hidden (review of d7f9495, Minor 3; re-review of b14804e): a project's skill of its name
    /// is used by the project's agents only, as home and Saffron agents never read a project's skill; a home one by every
    /// other agent. Placeholder wording, for the designer.
    /// </summary>
    internal static string ShippedSkillHidden(bool atHome, bool inProject, string name) => (atHome, inProject) switch
    {
        (true, true) => $"This project's agents use its own {name} skill; your home folder's is used in its place everywhere else.",
        (true, false) => $"Your home folder's {name} skill is used in its place.",
        _ => $"This project's agents use its own {name} skill; your home and Saffron's agents don't.",
    };

    /// <summary>The root and the file of a definition in a place; null when the place has no such root.</summary>
    private (string Root, string File)? FileOf(ThreadSource place, DefinitionRef definition)
    {
        if (!FrontMatter.NamePattern().IsMatch(definition.Name))
        {
            return null;
        }

        if (definition.Origin == AgentOrigin.BuiltIn)
        {
            return null;
        }

        DefinitionRootKind kind = KindOf(definition.Origin);
        if (Roots(place).FirstOrDefault(root => root.Kind == kind) is not { } found)
        {
            return null;
        }

        string file = definition.Kind == DefinitionKind.Agent
            ? ImportWriter.AgentTarget(found.Path, definition.Name)
            : Path.Combine(ImportWriter.SkillTarget(found.Path, definition.Name), SkillParser.FileName);
        return (found.Path, file);
    }

    private static string Shown(DefinitionRef definition)
    {
        string root = definition.Origin switch
        {
            AgentOrigin.Project => AppIdentity.ProjectFolderName,
            AgentOrigin.Saffron => DefinitionStore.SaffronRootName,
            _ => "~/" + AppIdentity.GlobalFolderName,
        };
        return definition.Kind == DefinitionKind.Agent
            ? $"{root}/{DefinitionStore.AgentsFolder}/{definition.Name}.md"
            : $"{root}/{DefinitionStore.SkillsFolder}/{definition.Name}/{SkillParser.FileName}";
    }


    /// <summary>A skills folder that cannot be listed lists nothing, rather than failing the whole list (infosec 3d, I-3).</summary>
    private static IEnumerable<string> SafeSkillNames(string root)
    {
        try
        {
            return [.. SkillNames(root)];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The skill folders of a root that have a <c>SKILL.md</c>, in order; no link is entered.</summary>
    private static IEnumerable<string> SkillNames(string root)
    {
        string folder = Path.Combine(root, DefinitionStore.SkillsFolder);
        if (!Directory.Exists(folder) || DefinitionStore.HasLinkFrom(root, Path.Combine(folder, "_")))
        {
            return [];
        }

        return Directory.EnumerateDirectories(folder)
            .Where(entry => !DefinitionStore.IsLink(entry) && File.Exists(Path.Combine(entry, SkillParser.FileName)))
            .Select(Path.GetFileName).OfType<string>()
            .Where(name => FrontMatter.NamePattern().IsMatch(name))
            .Order(StringComparer.Ordinal);
    }

    [LoggerMessage(EventId = 1100, Level = LogLevel.Information, Message = "A definition file was saved ({Kind})")]
    private static partial void DefinitionSavedLog(ILogger logger, DefinitionKind kind);

    [LoggerMessage(EventId = 1101, Level = LogLevel.Information, Message = "A definition file was not saved: {Reason}")]
    private static partial void DefinitionRefused(ILogger logger, DefinitionSaveRefusal reason);
}

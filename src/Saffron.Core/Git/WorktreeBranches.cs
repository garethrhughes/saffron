using System.Globalization;
using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;

namespace Saffron.Core.Git;

/// <summary>
/// The branch a New worktree thread gets (feature 0004, section 4.1, O-5; ADR 0044): <c>&lt;channel&gt;/&lt;slug&gt;-&lt;last 6 hex of the
/// thread id&gt;</c>. The slug is the title's first words, decomposed to ASCII, lower case, every run of anything but
/// <c>a-z0-9</c> one <c>-</c>, trimmed, at most 32 characters, <c>thread</c> when empty.
/// </summary>
public static class WorktreeBranches
{
    public const string Prefix = AppIdentity.BranchPrefix;
    public const int MostSlugLength = 32;
    public const int IdLength = 6;
    private const string EmptySlug = "thread";

    public static string Name(string title, string threadId)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentException.ThrowIfNullOrEmpty(threadId);
        if (threadId.Length < IdLength || !threadId.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException("A thread id is lower-case hex.", nameof(threadId));
        }

        // The last hex, not the first: thread ids are version 7, whose first hex is the time and shared for hours (X2c-I5).
        return Prefix + Slug(title) + "-" + threadId[^IdLength..];
    }

    public static string Slug(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        StringBuilder slug = new();
        bool dash = false;
        foreach (char character in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char lower = char.ToLowerInvariant(character);
            if (char.IsAsciiLetterLower(lower) || char.IsAsciiDigit(lower))
            {
                if (dash && slug.Length > 0)
                {
                    slug.Append('-');
                }

                dash = false;
                slug.Append(lower);
            }
            else
            {
                dash = true;
            }
        }

        string text = slug.ToString();
        if (text.Length > MostSlugLength)
        {
            text = text[..MostSlugLength].TrimEnd('-');
        }

        return text.Length == 0 ? EmptySlug : text;
    }

    /// <summary>
    /// Git's rules for a branch name (git-check-ref-format), as far as a name Saffron makes can break them: no empty
    /// part, no part starting with <c>.</c> or ending <c>.lock</c>, no <c>..</c>, no <c>@{</c>, no control character,
    /// space or <c>~^:?*[\</c>, no leading <c>-</c>, not ending in <c>/</c> or <c>.</c>. Git checks again at creation.
    /// </summary>
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('-') || name.EndsWith('/') || name.EndsWith('.') || name == "@"
            || name.Contains("..", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char character in name)
        {
            if (character < 0x20 || character == 0x7F || " ~^:?*[\\".Contains(character, StringComparison.Ordinal))
            {
                return false;
            }
        }

        foreach (string part in name.Split('/'))
        {
            if (part.Length == 0 || part.StartsWith('.') || part.EndsWith(".lock", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The base chosen first (O-6): the main checkout's branch, else <c>main</c>, else <c>master</c>, else the first.</summary>
    public static string? DefaultBase(RepositoryFacts repository, IReadOnlyList<BaseBranch> bases)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(bases);
        foreach (string? wanted in new[] { repository.CurrentBranch, "main", "master" })
        {
            if (wanted is not null && bases.Any(listed => !listed.IsRemote && listed.Name == wanted))
            {
                return wanted;
            }
        }

        return bases.Count == 0 ? null : bases[0].Name;
    }
}

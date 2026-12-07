using System.Globalization;
using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <param name="Binary">A header line said <c>Binary files … differ</c>: there are no lines.</param>
/// <param name="Lines">The first lines, at most the number asked for.</param>
/// <param name="TotalLines">Every line after a header: hunk headers and notes included, those beyond <paramref name="Lines"/> too.</param>
internal sealed record ParsedPatch(bool Binary, IReadOnlyList<PatchLine> Lines, int TotalLines);

/// <summary>
/// Reads one file's unified diff as <c>diff-tree -p</c> prints it (feature 0005, section 8.2), on bytes. A header (the
/// lines before a hunk) is not otherwise parsed: it holds the path, quoted by git's own rules, and what it says is known from
/// the raw entry. A hunk's header gives the number of lines on each side, and exactly that many are read as content,
/// so nothing a file contains can be taken for a header: a removed line reading <c>-- a/x</c> is a removed line. A type
/// change is two sections for one path (Z2d-7): the second section's header is skipped like the first. A literal path
/// also matches a folder of that name (a file turned into a folder, or back): git writes the file's own sections first,
/// and the parse stops at the next. The first section's <c>diff --git</c> line is checked to name the entry's path.
/// </summary>
internal static class PatchParser
{
    private static readonly byte[] HunkStart = "@@ -"u8.ToArray();
    private static readonly byte[] BinaryStart = "Binary files "u8.ToArray();
    private static readonly byte[] SectionStart = "diff --git "u8.ToArray();

    /// <param name="cut">The output reached its bound: a last line with no newline is half a line, and is dropped.</param>
    /// <param name="mostSections">How many sections are the file's own (infosec L-1): one, or two for a change of type. Any after them are another file's and are not read.</param>
    /// <exception cref="FormatException">A hunk header that is not <c>@@ -a[,b] +c[,d] @@</c>.</exception>
    /// <param name="path">The entry's path, which the first section's header must name; null for a patch between two blobs, which names none.</param>
    public static ParsedPatch Parse(ReadOnlySpan<byte> output, int mostLines, bool cut, int mostSections = 1, byte[]? path = null)
    {
        int sections = 0;
        List<PatchLine> lines = [];
        int total = 0;
        bool binary = false;
        bool inHeader = true;
        int oldLeft = 0;
        int newLeft = 0;
        int oldNumber = 0;
        int newNumber = 0;

        while (output.Length > 0)
        {
            int end = output.IndexOf((byte)'\n');
            if (end < 0 && cut)
            {
                break;
            }

            ReadOnlySpan<byte> line = end < 0 ? output : output[..end];
            output = end < 0 ? [] : output[(end + 1)..];

            if (oldLeft > 0 || newLeft > 0)
            {
                // An empty line is an empty context line (diff.suppressBlankEmpty in a user's config drops the space).
                byte first = line.Length == 0 ? (byte)PatchMarkers.Context : line[0];
                ReadOnlySpan<byte> text = line.Length == 0 ? line : line[1..];
                switch ((char)first)
                {
                    case PatchMarkers.Context:
                        Add(new PatchLine(PatchMarkers.Context, Text(text), oldNumber++, newNumber++));
                        oldLeft = Math.Max(0, oldLeft - 1);
                        newLeft = Math.Max(0, newLeft - 1);
                        continue;
                    case PatchMarkers.Removed:
                        Add(new PatchLine(PatchMarkers.Removed, Text(text), oldNumber++, null));
                        oldLeft = Math.Max(0, oldLeft - 1);
                        continue;
                    case PatchMarkers.Added:
                        Add(new PatchLine(PatchMarkers.Added, Text(text), null, newNumber++));
                        newLeft = Math.Max(0, newLeft - 1);
                        continue;
                    case PatchMarkers.Note:
                        Add(Note(line));
                        continue;
                    default:
                        // Not a line of a hunk: the hunk ended short of its counts. Read on as outside one.
                        oldLeft = 0;
                        newLeft = 0;
                        break;
                }
            }

            if (line.StartsWith(HunkStart))
            {
                (oldNumber, oldLeft, newNumber, newLeft) = Hunk(line);
                inHeader = false;
                Add(new PatchLine(PatchMarkers.Hunk, Text(line), oldNumber, newNumber));
            }
            else if (!inHeader && line.Length > 0 && line[0] == (byte)PatchMarkers.Note)
            {
                // About the last line of the hunk just read.
                Add(Note(line));
            }
            else
            {
                if (line.StartsWith(SectionStart) && ++sections > mostSections)
                {
                    // Another file's section (infosec L-1): git writes a file's own first, as a file sorts before a folder
                    // of its name, so the rest is never read (review 0001, design answers m-2).
                    break;
                }

                if (sections == 1 && path is not null && line.StartsWith(SectionStart) && !NamesPath(line, path))
                {
                    // That order is checked, not trusted (review of the 0001 fixes, item 7; infosec L-3).
                    throw new FormatException();
                }

                inHeader = true;
                binary |= line.StartsWith(BinaryStart);
            }
        }

        return new ParsedPatch(binary, lines, total);

        void Add(PatchLine line)
        {
            total++;
            if (lines.Count < mostLines)
            {
                lines.Add(line);
            }
        }
    }

    /// <summary>
    /// Whether a section's first line is <c>diff --git a/&lt;path&gt; b/&lt;path&gt;</c> for <paramref name="path"/>, each side as
    /// git writes a name: in C-style quotes when it has a control character, a quote or a backslash, and also a byte past
    /// ASCII unless <c>core.quotePath</c> is off.
    /// </summary>
    private static bool NamesPath(ReadOnlySpan<byte> line, byte[] path) =>
        line.SequenceEqual(SectionHeader(path, quoteHighBytes: true)) || line.SequenceEqual(SectionHeader(path, quoteHighBytes: false));

    private static byte[] SectionHeader(byte[] path, bool quoteHighBytes)
    {
        List<byte> header = [.. SectionStart];
        Quoted(header, "a/"u8, path, quoteHighBytes);
        header.Add((byte)' ');
        Quoted(header, "b/"u8, path, quoteHighBytes);
        return [.. header];
    }

    /// <summary>Git's <c>quote_c_style</c> of <paramref name="prefix"/> and <paramref name="path"/> as one name.</summary>
    private static void Quoted(List<byte> into, ReadOnlySpan<byte> prefix, byte[] path, bool quoteHighBytes)
    {
        bool quote = path.Any(value => NeedsQuote(value, quoteHighBytes));
        if (!quote)
        {
            into.AddRange(prefix);
            into.AddRange(path);
            return;
        }

        into.Add((byte)'"');
        into.AddRange(prefix);
        foreach (byte value in path)
        {
            if (!NeedsQuote(value, quoteHighBytes))
            {
                into.Add(value);
                continue;
            }

            into.Add((byte)'\\');
            char named = value switch
            {
                0x07 => 'a',
                0x08 => 'b',
                0x09 => 't',
                0x0A => 'n',
                0x0B => 'v',
                0x0C => 'f',
                0x0D => 'r',
                (byte)'"' => '"',
                (byte)'\\' => '\\',
                _ => '\0',
            };
            if (named != '\0')
            {
                into.Add((byte)named);
            }
            else
            {
                into.AddRange(Encoding.ASCII.GetBytes(Convert.ToString(value, 8).PadLeft(3, '0')));
            }
        }

        into.Add((byte)'"');
    }

    private static bool NeedsQuote(byte value, bool quoteHighBytes) =>
        value < 0x20 || value == (byte)'"' || value == (byte)'\\' || value == 0x7F || (quoteHighBytes && value >= 0x80);

    /// <summary>Git's words without the backslash and the space after it.</summary>
    private static PatchLine Note(ReadOnlySpan<byte> line) =>
        new(PatchMarkers.Note, Text(line.Length > 1 && line[1] == (byte)' ' ? line[2..] : line[1..]), null, null);

    /// <summary>Bytes as UTF-8; a sequence that is not UTF-8 becomes U+FFFD.</summary>
    private static string Text(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);

    /// <summary><c>@@ -a[,b] +c[,d] @@</c>: where each side starts and how many lines it has; a count left out is 1.</summary>
    private static (int OldStart, int OldCount, int NewStart, int NewCount) Hunk(ReadOnlySpan<byte> line)
    {
        ReadOnlySpan<byte> rest = line[HunkStart.Length..];
        (int oldStart, int oldCount) = Range(ref rest);
        if (rest.Length < 2 || rest[0] != (byte)' ' || rest[1] != (byte)'+')
        {
            throw new FormatException();
        }

        rest = rest[2..];
        (int newStart, int newCount) = Range(ref rest);
        if (!rest.StartsWith(" @@"u8))
        {
            throw new FormatException();
        }

        return (oldStart, oldCount, newStart, newCount);
    }

    private static (int Start, int Count) Range(ref ReadOnlySpan<byte> rest)
    {
        int start = Number(ref rest);
        if (rest.Length == 0 || rest[0] != (byte)',')
        {
            return (start, 1);
        }

        rest = rest[1..];
        return (start, Number(ref rest));
    }

    private static int Number(ref ReadOnlySpan<byte> rest)
    {
        int length = 0;
        while (length < rest.Length && rest[length] is >= (byte)'0' and <= (byte)'9')
        {
            length++;
        }

        if (length == 0 || !int.TryParse(rest[..length], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
        {
            throw new FormatException();
        }

        rest = rest[length..];
        return value;
    }
}

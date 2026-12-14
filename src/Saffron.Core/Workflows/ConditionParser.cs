using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Core.Text;

namespace Saffron.Core.Workflows;

/// <summary>Reads references (feature 0013, section 1): <c>&lt;id&gt;.&lt;field&gt;</c>, <c>inputs.&lt;name&gt;</c>, <c>thread.task</c>, <c>thread.diff</c>.</summary>
public static partial class References
{
    public const string Inputs = "inputs";
    public const string Thread = "thread";
    public const string Project = "project";
    public const string Task = "task";
    public const string Diff = "diff";

    /// <summary>The most parts a step reference has: the id and three fields.</summary>
    public const int MaxParts = 4;

    /// <summary>
    /// A step id: as an agent's name, with underscores too (the plan's <c>brief_ok</c>). It ends at <c>\z</c>: .NET's
    /// <c>$</c> matches before a final line break (infosec I-B, third re-review of 4a).
    /// </summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}\\z", RegexOptions.CultureInvariant)]
    public static partial Regex StepIdPattern();

    /// <summary>A field or input name, as a returned field's (feature 0007, section 1.2). It ends at <c>\z</c>, as a step id does.</summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}\\z", RegexOptions.CultureInvariant)]
    public static partial Regex FieldPattern();

    /// <summary>Ids a step may not take: the first part of the other kinds of reference.</summary>
    public static bool IsReservedId(string id) => id is Inputs or Thread or Project;

    /// <summary>
    /// Reads <paramref name="text"/> as a reference with at least one dot. A bare id is not a reference here. Returns
    /// null when it is not shaped like one; <paramref name="problem"/> is set when it is shaped like one but wrong.
    /// </summary>
    public static Reference? TryParse(string text, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(text);
        problem = null;
        string[] parts = text.Split('.');
        if (parts.Length < 2 || parts.Any(part => part.Length == 0) || !StepIdPattern().IsMatch(parts[0]))
        {
            return null;
        }

        switch (parts[0])
        {
            case Inputs:
                if (parts.Length != 2 || !FieldPattern().IsMatch(parts[1]))
                {
                    problem = $"{text} is not inputs.<name>.";
                    return null;
                }

                return new Reference(ReferenceKind.Input, parts[1], []);
            case Thread:
                if (parts.Length != 2 || parts[1] is not (Task or Diff))
                {
                    problem = $"{text} is not thread.task or thread.diff.";
                    return null;
                }

                return new Reference(ReferenceKind.Thread, parts[1], []);
            case Project:
                return null;
            default:
                if (parts.Length > MaxParts)
                {
                    problem = $"{text} has more than {MaxParts - 1} fields after the step id.";
                    return null;
                }

                if (parts.Skip(1).FirstOrDefault(part => !FieldPattern().IsMatch(part)) is string bad)
                {
                    problem = $"{text} has a field, {bad}, that is not lower-case letters, digits and underscores.";
                    return null;
                }

                return new Reference(ReferenceKind.Step, parts[0], [.. parts.Skip(1)]);
        }
    }
}

/// <summary>
/// Reads a condition string (feature 0013, section 2.3): <c>&lt;ref&gt; &lt;op&gt; &lt;literal&gt;</c>,
/// <c>&lt;ref&gt; in [..]</c> or <c>&lt;id&gt; is skipped</c>. Tokenised by hand; nothing is evaluated as code.
/// Throws <see cref="FormatException"/> with the reason.
/// </summary>
public static class ConditionParser
{
    public const int MaxLength = 1000;
    public const int MaxInValues = 32;

    /// <summary>The word that tests a value against a list: <c>&lt;ref&gt; in [..]</c>.</summary>
    public const string InWord = "in";

    /// <summary>The words that test a step for a skip: <c>&lt;id&gt; is skipped</c>.</summary>
    public const string IsWord = "is";

    public const string SkippedWord = "skipped";

    /// <summary>The comparison operators, each to its meaning.</summary>
    public static IReadOnlyDictionary<string, CompareOp> Operators { get; } = new Dictionary<string, CompareOp>(StringComparer.Ordinal)
    {
        ["=="] = CompareOp.Equal,
        ["!="] = CompareOp.NotEqual,
        [">"] = CompareOp.Greater,
        ["<"] = CompareOp.Less,
        [">="] = CompareOp.GreaterOrEqual,
        ["<="] = CompareOp.LessOrEqual,
    };

    /// <summary>Every one-line form the parser knows: each operator, <c>in</c> and <c>is skipped</c> (the shipped skill's drift tests, feature 0019, AC-6).</summary>
    public static IReadOnlyList<string> Forms { get; } = [.. Operators.Keys, InWord, IsWord + " " + SkippedWord];

    private enum TokenKind
    {
        Word,
        String,
        Number,
        Operator,
        Open,
        Close,
        Comma,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    public static Condition Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxLength)
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"The condition is longer than {MaxLength:N0} characters."));
        }

        List<Token> tokens = Tokenise(text);
        if (tokens.Count == 0)
        {
            throw new FormatException("The condition is empty.");
        }

        if (tokens[0].Kind != TokenKind.Word)
        {
            throw new FormatException("A condition starts with a reference, such as reviewer.verdict.");
        }

        string left = tokens[0].Text;
        if (tokens.Count == 3 && tokens[1] is { Kind: TokenKind.Word, Text: IsWord } && tokens[2] is { Kind: TokenKind.Word, Text: SkippedWord })
        {
            if (!References.StepIdPattern().IsMatch(left) || References.IsReservedId(left))
            {
                throw new FormatException($"{left} is skipped names a step id, without a field.");
            }

            return new SkippedCondition(left);
        }

        Reference reference = ReferenceOf(left);
        if (tokens.Count < 2)
        {
            throw new FormatException($"{left} is not followed by ==, !=, >, <, >=, <=, in or is skipped.");
        }

        if (tokens[1] is { Kind: TokenKind.Word, Text: InWord })
        {
            return new InCondition(reference, ListOf(tokens));
        }

        if (tokens[1].Kind != TokenKind.Operator)
        {
            throw new FormatException($"{tokens[1].Text} is not ==, !=, >, <, >=, <=, in or is skipped.");
        }

        if (!Operators.TryGetValue(tokens[1].Text, out CompareOp op))
        {
            throw new FormatException($"{tokens[1].Text} is not ==, !=, >, <, >=, <=, in or is skipped.");
        }

        if (tokens.Count != 3)
        {
            throw new FormatException(tokens.Count < 3 ? "The comparison has no value after it." : "The condition has more after its value; join conditions with all: or any:.");
        }

        return new CompareCondition(reference, op, LiteralOf(tokens[2]));
    }

    private static Reference ReferenceOf(string text)
    {
        Reference? reference = References.TryParse(text, out string? problem);
        if (reference is null)
        {
            throw new FormatException(problem ?? $"{text} is not a reference such as reviewer.verdict or inputs.brief.");
        }

        if (reference.Kind == ReferenceKind.Thread)
        {
            throw new FormatException($"{text} cannot be compared; a condition reads a step's field or an input.");
        }

        return reference;
    }

    private static List<Literal> ListOf(List<Token> tokens)
    {
        if (tokens.Count < 4 || tokens[2].Kind != TokenKind.Open || tokens[^1].Kind != TokenKind.Close)
        {
            throw new FormatException("in is followed by a list of values in [ and ].");
        }

        List<Literal> values = [];
        for (int index = 3; index < tokens.Count - 1; index++)
        {
            values.Add(LiteralOf(tokens[index]));
            index++;
            if (index < tokens.Count - 1 && tokens[index].Kind != TokenKind.Comma)
            {
                throw new FormatException("The values in [ and ] are separated by commas.");
            }

            if (index == tokens.Count - 2 && tokens[index].Kind == TokenKind.Comma)
            {
                throw new FormatException("The list ends with a comma.");
            }
        }

        if (values.Count == 0 || values.Count > MaxInValues)
        {
            throw new FormatException(values.Count == 0 ? "The list after in is empty." : $"The list after in has more than {MaxInValues} values.");
        }

        return values;
    }

    private static Literal LiteralOf(Token token) => token switch
    {
        { Kind: TokenKind.String } => new Literal(LiteralKind.Text, token.Text),
        { Kind: TokenKind.Number } => new Literal(LiteralKind.Number, token.Text),
        { Kind: TokenKind.Word, Text: "true" or "false" } => new Literal(LiteralKind.Boolean, token.Text),
        { Kind: TokenKind.Word, Text: "null" } => new Literal(LiteralKind.Null, "null"),
        _ => throw new FormatException($"{token.Text} is not a value: write a string in double quotes, a number, true, false or null."),
    };

    private static List<Token> Tokenise(string text)
    {
        List<Token> tokens = [];
        int index = 0;
        while (index < text.Length)
        {
            char c = text[index];
            if (c is ' ' or '\t')
            {
                index++;
            }
            else if (c == '"')
            {
                StringBuilder value = new();
                index++;
                bool closed = false;
                while (index < text.Length)
                {
                    char next = text[index++];
                    if (next == '"')
                    {
                        closed = true;
                        break;
                    }

                    if (next == '\\')
                    {
                        if (index == text.Length || text[index] is not ('"' or '\\'))
                        {
                            throw new FormatException("A string may escape only \\\" and \\\\.");
                        }

                        next = text[index++];
                    }
                    else if (char.IsControl(next))
                    {
                        throw new FormatException("A string has a control character.");
                    }

                    value.Append(next);
                }

                if (!closed)
                {
                    throw new FormatException("A string has no closing double quote.");
                }

                // Infosec's final review of 4c, L-1: a value that draws as nothing or moves its neighbours would make the
                // condition Stages shows read as another than the one tested.
                string literal = value.ToString();
                if (!string.Equals(HiddenCharacters.Replace(literal), literal, StringComparison.Ordinal))
                {
                    throw new FormatException("A string has a character that draws as nothing or moves its neighbours.");
                }

                tokens.Add(new Token(TokenKind.String, literal));
            }
            else if (c is '[' or ']' or ',')
            {
                tokens.Add(new Token(c switch { '[' => TokenKind.Open, ']' => TokenKind.Close, _ => TokenKind.Comma }, c.ToString()));
                index++;
            }
            else if (c is '=' or '!' or '<' or '>')
            {
                int start = index++;
                if (index < text.Length && text[index] == '=')
                {
                    index++;
                }

                string op = text[start..index];
                if (op is "=" or "!")
                {
                    throw new FormatException($"{op} is not an operator; write == or !=.");
                }

                tokens.Add(new Token(TokenKind.Operator, op));
            }
            else if (c == '-' || char.IsAsciiDigit(c))
            {
                int start = index++;
                while (index < text.Length && (char.IsAsciiDigit(text[index]) || text[index] == '.'))
                {
                    index++;
                }

                string number = text[start..index];
                if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                {
                    throw new FormatException($"{number} is not a number.");
                }

                tokens.Add(new Token(TokenKind.Number, number));
            }
            else if (char.IsAsciiLetterLower(c))
            {
                int start = index++;
                while (index < text.Length && (char.IsAsciiLetterLower(text[index]) || char.IsAsciiDigit(text[index]) || text[index] is '_' or '-' or '.'))
                {
                    index++;
                }

                tokens.Add(new Token(TokenKind.Word, text[start..index]));
            }
            else
            {
                throw new FormatException(char.IsControl(c) ? "The condition has a control character." : $"{c} is not part of a condition.");
            }
        }

        return tokens;
    }
}

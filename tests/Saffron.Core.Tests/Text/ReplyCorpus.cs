namespace Saffron.Core.Tests.Text;

/// <summary>Replies that hold every form of feature 0041, for the properties that every text must have.</summary>
internal static class ReplyCorpus
{
    public static IReadOnlyList<string> Forms { get; } =
    [
        "Here:\n| a | b |\n|---|:-:|\n| 1 | `x \\| y` |\n| 2 | ~~z~~ |\n\nafter",
        "| a | b |\n|---|---|\n| 1 | 2 | 3 |",
        "a | b\n--- | ---\n1 | 2\n# done",
        "See [the plan](https://example.test/a_(b) \"A title\"), <https://example.test/c> and https://example.test/d.",
        "![a cat](https://example.test/cat.png) and ![](cat.png) and [up](../README.md)",
        "- one\n  - two\n    - three\n\n      more of three\n  - four\n1. five\n   ```sh\n   ls\n   ```\n2. six",
        "- [ ] to do\n- [x] done\n- [X] done too\n- [y] no box",
        "> quoted\n> > deeper\n>\n> - in a list\n>   still\nlazy\n\n> another",
        "Title\n===\nUnder\n---\ntwo\nlines\n---\n***\n_ _ _",
        "~~~py title\nx = 1\n```\n~~~\n````\n```\n````",
        "    code\n\n    more\nnot code",
        "- - - a\n* * *\n- ---\n-\n  late",
        "\\*not\\* a &amp; b &copy; &bogus; &#65; line\\\nnext",
        "text\n|\n|-|\n:-\n==\n",
        ">>>>>>>>>> deep\n- - - - - - - - - - deep",
        "1. a\n\t- tab\n\n\t  para",
        "```not `a` fence\n``` neither `",
    ];
}

using System.Collections;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Commands;

/// <summary>The texts of <paramref name="lines"/>, read from them: a large output's lines are held once.</summary>
internal sealed class LineTexts(IReadOnlyList<StyledLine> lines) : IReadOnlyList<string>
{
    public int Count => lines.Count;

    public string this[int index] => lines[index].Text;

    public IEnumerator<string> GetEnumerator() => lines.Select(line => line.Text).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

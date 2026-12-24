namespace Saffron.Core.Text;

/// <summary>
/// Counts the characters and pieces the reply parser looks at (feature 0041, AC-4), so that a test can hold it to a number
/// of steps for each character without measuring time (ADR 0056).
/// </summary>
internal sealed class StepCount
{
    public long Total { get; private set; }

    public void Add(long steps = 1) => Total += steps;
}

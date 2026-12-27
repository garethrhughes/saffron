namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Which cases a run asks (feature 0046, AC-20). Only a run that can count asks the list written after the instructions were final: a quick look
/// would use it up, since whoever sees its answers may tune the instructions by them.
/// </summary>
/// <param name="HeldOut">How many it leaves out. Their number is all a quick look says of them.</param>
internal sealed record CheckerSelection(IReadOnlyList<CheckerCase> Cases, int HeldOut)
{
    /// <param name="quick">The person asked for a look.</param>
    public static bool IsQuickLook(int runs, bool quick) => quick || runs < CheckerReport.RunsThatCount;

    public static CheckerSelection Of(IReadOnlyList<CheckerCase> all, int runs, bool quick)
    {
        CheckerCase[] asked = [.. all.Where(one => !IsQuickLook(runs, quick) || one.List != CheckerReport.WrittenAfter)];
        return new CheckerSelection(asked, all.Count - asked.Length);
    }
}

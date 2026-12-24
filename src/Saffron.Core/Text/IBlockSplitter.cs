namespace Saffron.Core.Text;

/// <summary>
/// What cuts a reply into blocks: <see cref="BlockSplitter"/>. The interface is where its readers meet it, so that what they do
/// when it throws can be tested (feature 0041, AC-4; infosec S-1): it reads text from outside, and no text may end a turn.
/// </summary>
internal interface IBlockSplitter
{
    void Append(string text, List<SplitEvent> output);

    void Complete(List<SplitEvent> output);
}

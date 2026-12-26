using Saffron.Contracts.Shells;

namespace Saffron.UI.Terminal;

/// <summary>A paste the user reads and answers first (feature 0045, AC-14); yes is <see cref="ShellTerminal.ConfirmPaste"/>.</summary>
/// <param name="Shell">The one it was meant for: the view can show another by the time of the answer.</param>
/// <param name="IsTypingDropped">Keys typed after it, while it waited for the clipboard, were not sent: they were meant to follow it. The page says so.</param>
public sealed record ShellPasteQuestion(ShellId Shell, ShellPasteAsks Asks, bool IsTypingDropped);

/// <summary>Nothing was pasted.</summary>
/// <param name="Reason">Null when the program that has the clipboard didn't answer.</param>
/// <param name="IsTypingDropped">As <see cref="ShellPasteQuestion.IsTypingDropped"/>.</param>
public sealed record ShellPasteFailure(ShellId Shell, ShellPasteRefusal? Reason, bool IsTypingDropped);

using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>The line over a card's buttons while a part of what it asks about was never in view (feature 0044, infosec M-4; PLACEHOLDER placement and words, a designer question).</summary>
public sealed partial class TranscriptRowTemplate
{
    public const string CardOutOfViewId = "span:card-out-of-view";

    /// <summary>"Part of this command is out of view." and "Show it", which brings the first part not seen yet into view, a view's height at a time.</summary>
    private sealed class HeldLine : Grid
    {
        private readonly View _row;
        private readonly CardWatch _watch;
        private readonly View _card;
        private readonly Action<SelectableLabel> _made;

        // Made when they are first needed: a card that fits has none of it.
        private SelectableLabel? _text;
        private ContentButton? _show;

        /// <param name="row">The card's row view.</param>
        /// <param name="card">Takes the keyboard when the line goes with it.</param>
        /// <param name="made">Told what the sentence is drawn in, once there is one.</param>
        public HeldLine(View row, CardWatch watch, View card, Action<SelectableLabel> made)
        {
            (_row, _watch, _card, _made) = (row, watch, card, made);
            ColumnSpacing = Metrics.ApprovalCard.ButtonGap;
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
            IsVisible = false;
        }

        /// <summary>Shows <paramref name="sentence"/>, or nothing when it is null.</summary>
        /// <param name="isPending">False once the card was answered: its buttons answer nothing then.</param>
        public void Show(string? sentence, bool isPending)
        {
            if (sentence is not null && _text is null)
            {
                Make();
            }

            if (_text is null || _show is null)
            {
                return;
            }

            if (sentence is null && IsVisible && ReferenceEquals(ContentButton.KeyboardFocused, _show))
            {
                // Not to a button: the next press of the same key would answer.
                KeyboardStop.Focus(_card);
            }

            _text.Text = sentence ?? string.Empty;
            _show.IsEnabled = isPending;
            IsVisible = _show.IsVisible = sentence is not null;
        }

        private void Make()
        {
            _text = Said(TextStyles.CaptionWrap, "Color.TextPrimary");
            _text.VerticalOptions = LayoutOptions.Center;
            _made(_text);
            DesignId.SetId(_text, CardOutOfViewId);
            _show = ApprovalCardView.RaisedButton(RunSentences.ShowUnseen, Spinner());
            SemanticProperties.SetHint(_show, RunSentences.ShowUnseenHint);
            _show.Clicked += (_, _) =>
            {
                if (VirtualList.Around(_row) is { } list && _watch.ShowNextUnseen(list.Height) is { } top && _row.BindingContext is { } shown)
                {
                    list.ShowFrom(shown, top);
                }
            };
            this.Add(_text, 0, 0);
            this.Add(_show, 1, 0);
        }
    }

    /// <summary>What a screen reader says after a button's name: why it is held back, or else <paramref name="hint"/>.</summary>
    private static void SayHeld(ContentButton button, string? outOfView, string? hint = null) =>
        SemanticProperties.SetHint(button, outOfView is null ? hint : RunSentences.HeldUntilSeen(outOfView));
}

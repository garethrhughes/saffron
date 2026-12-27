using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionDetailView : ContentView
{
    private const double NarrowWidth = (2 * Metrics.Connections.FieldMinWidth) + Metrics.Connections.FieldGap;
    private const int HeaderColumns = 5;

    private ConnectionDetailViewModel? _connection;

    public ConnectionDetailView()
    {
        InitializeComponent();
        KeyboardFocus.SetLeft(CommandBox, OnFormFieldLeft);
        KeyboardFocus.SetLeft(ArgumentsEditor, OnFormFieldLeft);
        ConnectionAddressView.TellPresses(SaveAddressButton, () => _connection?.AddressField);
        Press(SignInButton, ConnectionSignInButton.SignIn);
        Press(AnswerButton, ConnectionSignInButton.Answer);
        Press(CancelSignInButton, ConnectionSignInButton.Cancel);
        Press(SignOutButton, ConnectionSignInButton.SignOut);
    }

    /// <summary>These take each other's place, so the page is told of a press as it begins: whether it counts is settled then.</summary>
    private void Press(Button button, ConnectionSignInButton which)
    {
        PressStart.SetBegan(button, isPointer => _connection?.SignIn.PressBegan(which, isPointer));
        button.Clicked += (_, _) => _connection?.SignIn.Press(which);
    }

    /// <summary>The fields of a value, just opened, come into view with what is said over them and their buttons.</summary>
    internal void BringEntry() => Page.Bring(ValueEntryBox, Metrics.Connections.NoticeGap);

    /// <summary>The field for a client id, just opened, comes into view with what is said over it.</summary>
    internal void BringClientId() => Page.Bring(ClientIdPart, Metrics.Connections.NoticeGap);

    /// <summary>What stands under the command, or under its arguments, comes into view.</summary>
    internal void BringForm(ConnectionsFocus focus, object? item)
    {
        if (_connection is not null)
        {
            Page.Bring(ConnectionsView.PartOf(focus, item, LineView, FormView, _connection.Form), Metrics.Connections.NoticeGap);
        }
    }

    /// <summary>Start is about to go dead: the keyboard goes to Remove, if Start has it.</summary>
    internal void LeaveStart()
    {
        if (KeyboardFocus.IsIn(StartButton))
        {
            RemoveButton.Focus();
        }
    }

    /// <summary>The keyboard is in the connection's sign-in: on a button, or in the field for a client id, which goes when the buttons change.</summary>
    internal bool IsInSignIn => KeyboardFocus.IsIn(SignInPart);

    internal static bool IsNarrow(double width) => width < NarrowWidth;

    /// <param name="width">The column's width.</param>
    /// <param name="rest">What is left at its right.</param>
    internal void FitColumn(double width, double rest)
    {
        Column.Margin = new Thickness(0, 0, rest, 0);

        // The frame's header wraps, and its fields are at least 200 wide or one under the other.
        bool narrow = IsNarrow(width);
        Grid.SetRow(StateLine, narrow ? 1 : 0);
        Grid.SetColumn(StateLine, narrow ? 0 : 1);
        Grid.SetColumnSpan(StateLine, narrow ? HeaderColumns : 1);
        Grid.SetRow(ArgumentsField, narrow ? 1 : 0);
        Grid.SetColumn(ArgumentsField, narrow ? 0 : 1);
        Grid.SetColumnSpan(CommandField, narrow ? 2 : 1);
        Grid.SetColumnSpan(ArgumentsField, narrow ? 2 : 1);
        ValueFields.IsNarrow = narrow;
        CommandFields.ColumnDefinitions[0].Width = narrow ? GridLength.Star : new GridLength(Metrics.Connections.CommandWidth);
        ArgumentsField.Margin = new Thickness(0, narrow ? Metrics.Connections.FieldGap : 0, 0, 0);
    }

    /// <summary>What <paramref name="focus"/> stands for here; null when this connection has no such thing to focus.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.ValueField => _connection?.ValueEntry is { AsksName: true } ? ValueNameBox : ValueBox,
        ConnectionsFocus.Value => ValueRows.Children.OfType<View>().FirstOrDefault(row => row.BindingContext is ConnectionValueLine line && line.Name == item as string) is { } found
            ? found.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault(button => button.IsEnabled) ?? AddValueButton
            : AddValueButton,
        ConnectionsFocus.FormAddress => AddressView.Box,
        ConnectionsFocus.FormCommand => CommandBox,
        ConnectionsFocus.FormArguments or ConnectionsFocus.FormAddValue => ArgumentsEditor,
        ConnectionsFocus.FormOffer or ConnectionsFocus.FormSplit or ConnectionsFocus.FormValue => LineView.TargetOf(focus, item) ?? FormView.TargetOf(focus, item) ?? CommandBox,
        ConnectionsFocus.AgentChip => AgentChips.GetVisualTreeDescendants().OfType<ContentButton>().LastOrDefault(),
        ConnectionsFocus.ReplaceOld => OldValueRows.Children.OfType<Button>().FirstOrDefault(button => button.IsEnabled && button.BindingContext is ConnectionValueLine line && line.Name == item as string)
            ?? TargetOf(ConnectionsFocus.StartButton, null),
        ConnectionsFocus.StartButton => _connection is { CanStart: true } ? StartButton : RemoveButton.IsVisible ? RemoveButton : null,
        ConnectionsFocus.ClientId => ClientIdBox,
        ConnectionsFocus.SignIn => _connection?.SignIn switch
        {
            { IsEntering: true } => ClientIdBox,
            { CanSignIn: true } => SignInButton,
            { CanAnswer: true } => AnswerButton,
            { CanCancel: true } => CancelSignInButton,
            { CanSignOut: true } => SignOutButton,
            _ => TargetOf(ConnectionsFocus.StartButton, null),
        },
        _ => null,
    };

    /// <summary>What was typed there is looked at once the field is left (issue #86, AC-32).</summary>
    private void OnFormFieldLeft()
    {
        if (_connection is { CanEditCommand: true } connection)
        {
            connection.Form.LookSoon();
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _connection = BindingContext as ConnectionDetailViewModel;
    }
}

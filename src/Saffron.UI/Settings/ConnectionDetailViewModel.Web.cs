using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>What the page has for a web server (feature 0042, AC-15, AC-17, AC-22): its address, which the user can change, and no command.</summary>
public sealed partial class ConnectionDetailViewModel
{
    private Task _saveAddress = Task.CompletedTask;
    private string _pressedAddress = string.Empty;

    /// <summary>The addresses handed over and not answered yet.</summary>
    private readonly List<string> _handedOverAddresses = [];

    public bool IsWeb => Row.Web is not null;

    /// <summary>It is a program Saffron runs.</summary>
    public bool IsProgram => Row.Web is null;

    /// <summary>The address as typed, and what Saffron reads in it.</summary>
    public ConnectionAddressField AddressField { get; }

    /// <summary>Signing in to it through the browser (feature 0043).</summary>
    public ConnectionSignInViewModel SignIn { get; }

    public bool CanEditAddress => IsWeb && IsUsers;

    /// <summary>It is shown whole, and only its file can change it.</summary>
    public bool HoldsAddress => IsWeb && !IsUsers;

    public bool IsAddressChanged => CanEditAddress && !string.Equals(AddressField.Text.Trim(), Row.Web!.Address, StringComparison.Ordinal);

    public string AddressName => $"{ConnectionSentences.AddressLabel} of {Called}";

    public string SaveAddressName => $"Save the address of {Called}";

    public string CancelAddressName => $"Cancel changing the address of {Called}";

    public string UseKept => IsWeb ? ConnectionSentences.UseKeptKeys : ConnectionSentences.UseKept;

    public string UseKeptText => IsWeb ? ConnectionSentences.UseKeptKeysText : ConnectionSentences.UseKeptText;

    /// <summary>A key can be sent there: not over http (AC-17).</summary>
    private bool TakesKeys => Row.Web is not { IsEncrypted: false };

    /// <summary>Nothing beside Save warns of the address (review 0003, answer 2).</summary>
    public bool FillsSaveAddress => !AddressField.Warns;

    private void OnAddressChanged()
    {
        OnPropertyChanged(nameof(IsAddressChanged));
        SaveAddressCommand.NotifyCanExecuteChanged();
    }

    /// <summary>All that depends on which kind it is.</summary>
    partial void OnRowChanged(ConnectionRow value)
    {
        foreach (string name in (string[])[nameof(IsWeb), nameof(IsProgram), nameof(CanEditAddress), nameof(HoldsAddress), nameof(IsAddressChanged), nameof(CanAddValueHere), nameof(ValuesTitle), nameof(NoValuesText), nameof(AddValueText), nameof(AddValueName), nameof(KeptFor), nameof(UseKept), nameof(UseKeptText), nameof(UseKeptName)])
        {
            OnPropertyChanged(name);
        }

        SaveAddressCommand?.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(IsAddressChanged), AllowConcurrentExecutions = true)]
    private Task SaveAddressAsync()
    {
        // With nothing changed since, another press is the same one.
        if (!_saveAddress.IsCompleted && AddressField.Text == _pressedAddress)
        {
            return _saveAddress;
        }

        _pressedAddress = AddressField.Text;
        return _saveAddress = CheckAddressAsync(_page.Moves);
    }

    /// <param name="moves">Where the user was at the press: Save isn't done for one who has gone on.</param>
    private async Task CheckAddressAsync(int moves)
    {
        if (AddressField.Text.AsSpan().Trim().IsEmpty)
        {
            _page.Say(ConnectionSentences.AddressMissing);
            _page.AskFocus(ConnectionsFocus.FormAddress);
            return;
        }

        string text = AddressField.Text;
        ConnectionWebRow? read = await AddressField.TellAsync().ConfigureAwait(false);
        await (await _page.OnUiAsync(() =>
        {
            if (_page.Moves != moves || AddressField.Text != text)
            {
                return Task.CompletedTask;
            }

            if (read is null)
            {
                _page.AskFocus(ConnectionsFocus.FormAddress);
                return Task.CompletedTask;
            }

            return ReplaceAddressAsync(read, text);
        }).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private Task ReplaceAddressAsync(ConnectionWebRow web, string typed)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        _handedOverAddresses.Add(web.Address);
        return _page.ChangeAsync(seen, (settings, version) => settings.SetAddressAsync(version, connection, web.Address, CancellationToken.None), change =>
        {
            _handedOverAddresses.Remove(web.Address);
            if (!change.IsWritten)
            {
                return;
            }

            // The engine's state follows; until then this is what the file has. What was typed since stays.
            bool untouched = AddressField.Text == typed;
            _page.TookRun(seen, row => row with { Web = web });
            if (seen.Runs(Row))
            {
                Row = Row with { Web = web };
                CloseEntryOfAnotherAddress();
            }

            if (untouched)
            {
                AddressField.Take(Row.Web);
                _page.AskFocus(ConnectionsFocus.StartButton, Ref, seen);
            }
        });
    }

    [RelayCommand]
    private void CancelAddress()
    {
        AddressField.Take(Row.Web);
        _page.AskFocus(ConnectionsFocus.StartButton, Ref);
    }

    /// <summary>For the kept keys: each address one was entered for, whole, and the one it is at now (AC-15).</summary>
    private QuestionLine[] KeptForAddresses =>
    [
        .. Row.Values.Where(value => value.State == ConnectionValueState.ForAnotherCommand && value.EnteredFor is not null).Select(value => value.EnteredFor!).Distinct(StringComparer.Ordinal)
            .Select(address => new QuestionLine(QuestionLineKind.Word, address) { Label = ConnectionSentences.EnteredFor, LabelWidth = Metrics.Connections.KeptLabelWidth }),
        new QuestionLine(QuestionLineKind.Word, Row.Web!.Address) { Label = ConnectionSentences.Now, LabelWidth = Metrics.Connections.KeptLabelWidth, Margin = Metrics.Connections.WordLineMargin },
    ];
}

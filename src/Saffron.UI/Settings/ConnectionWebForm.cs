using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>
/// The web server's half of the Add form (feature 0042, AC-2, AC-16, AC-17, AC-21): its address, and the keys it is sent, each by its header. A key leaves its
/// field as it is handed over, and is said to be missing when it isn't there again; over http there is none.
/// </summary>
public sealed partial class ConnectionWebForm : ObservableObject
{
    private readonly ConnectionsViewModel _page;
    private int _added;

    internal ConnectionWebForm(ConnectionsViewModel page, System.Windows.Input.ICommand submit)
    {
        _page = page;
        SubmitCommand = submit;
        AddressField = new ConnectionAddressField(page, ConnectionSentences.AddressFieldName, ConnectionSentences.AddressForm, submit);
        AddressField.Changed += Changed;
        AddressField.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(ConnectionAddressField.Web))
            {
                OnPropertyChanged(nameof(ShowsKeys));
                OnPropertyChanged(nameof(Reach));
                OnPropertyChanged(nameof(ReachPoints));
            }
        };
        Keys.Add(First());
    }

    public ConnectionAddressField AddressField { get; }

    public System.Windows.Input.ICommand SubmitCommand { get; }

    public ObservableCollection<ConnectionWebKey> Keys { get; } = [];

    /// <summary>Not for an address over http, which is sent no key.</summary>
    public bool ShowsKeys => AddressField.TakesKeys;

    public bool CanAddKey => Keys.Count < ConnectionHeaderNames.MostOfAConnection;

    /// <summary>What a key can reach, by the site's name once that is known.</summary>
    public string Reach => ConnectionWords.KeyReach(AddressField.Web?.Host ?? ConnectionSentences.ThisServer);

    /// <summary>The same, one fact on each line (DQ-374).</summary>
    public IReadOnlyList<string> ReachPoints => ConnectionSentences.Points(Reach);

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page => _page;

    /// <summary>The user left the form with a key in it, and has to enter it again.</summary>
    [ObservableProperty]
    public partial bool WasEmptied { get; private set; }

    /// <summary>Goes up with every change of anything here.</summary>
    internal int Revision { get; private set; }

    internal void Changed() => Revision++;

    private ConnectionWebKey First() => new(this, ++_added, ConnectionHeaderNames.Authorization, isAsked: false);

    [RelayCommand(CanExecute = nameof(CanAddKey))]
    private void AddKey()
    {
        bool hasAuthorization = Keys.Any(key => string.Equals(key.Name, ConnectionHeaderNames.Authorization, StringComparison.OrdinalIgnoreCase));
        ConnectionWebKey added = new(this, ++_added, hasAuthorization ? string.Empty : ConnectionHeaderNames.Authorization, isAsked: true);
        Keys.Add(added);
        KeysChanged();
        _page.AskFocus(ConnectionsFocus.FormKey, added);
    }

    internal void Remove(ConnectionWebKey key)
    {
        int at = Keys.IndexOf(key);
        key.ValueText = string.Empty;
        Keys.Remove(key);
        WasEmptied &= Keys.Any(each => each.IsNeeded);
        KeysChanged();
        _page.AskFocus(ConnectionsFocus.FormKey, Keys.Count == 0 ? null : Keys[Math.Clamp(at, 0, Keys.Count - 1)]);
    }

    private void KeysChanged()
    {
        Changed();
        OnPropertyChanged(nameof(CanAddKey));
        AddKeyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Whether the keys can be handed over; when not, says why and takes the keyboard there.</summary>
    internal bool IsReady(ConnectionWebRow web)
    {
        if (!web.IsEncrypted)
        {
            return true;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (ConnectionWebKey key in Keys.Where(key => !key.IsLeftOut))
        {
            string? why = key.Name.Length == 0 ? ConnectionSentences.HeaderMissing
                : !ConnectionHeaderNames.HasForm(key.Name) ? ConnectionSentences.NotAHeader
                : ConnectionHeaderNames.IsRefused(key.Name) ? ConnectionSentences.RefusedHeader
                : key.ValueText.Length == 0 ? ConnectionSentences.KeyMissing
                : HeaderValue.WhyNot(HeaderValue.OfTyped(key.Name, new SecretText(key.ValueText)).Value) is string reason ? reason
                : !names.Add(ConnectionHeaderNames.Key(key.Name)) ? ConnectionSentences.TwoOfOneHeader
                : null;
            if (why is not null)
            {
                _page.Say(why);
                _page.AskFocus(ConnectionsFocus.FormKey, key);
                return false;
            }
        }

        return true;
    }

    /// <summary>The keys, each out of its field in the same step; none over http, and what was typed goes all the same.</summary>
    internal IReadOnlyList<ConnectionNewValue> HandOver(ConnectionWebRow web)
    {
        WasEmptied = false;
        ConnectionWebKey[] given = [.. Keys.Where(key => !key.IsLeftOut)];
        ConnectionNewValue[] values = [.. given.Select(key => key.HandOver())];
        return web.IsEncrypted ? values : [];
    }

    /// <summary>The first that has to be entered again.</summary>
    internal ConnectionWebKey? FirstEmpty => !ShowsKeys ? null : Keys.FirstOrDefault(key => key is { IsNeeded: true, ValueText.Length: 0 });

    /// <summary>The user goes to another connection: the keys go, and the rest of what was typed stays.</summary>
    internal void Leave()
    {
        foreach (ConnectionWebKey key in Keys.Where(key => key.ValueText.Length > 0))
        {
            _ = key.HandOver();
            WasEmptied = true;
        }
    }

    internal void Clear()
    {
        foreach (ConnectionWebKey key in Keys)
        {
            key.ValueText = string.Empty;
        }

        Keys.Clear();
        _added = 0;
        Keys.Add(First());
        WasEmptied = false;
        AddressField.Take(null);
        KeysChanged();
    }
}

/// <summary>A key a web server is sent: its header, and a masked field.</summary>
public sealed partial class ConnectionWebKey : ObservableObject
{
    private readonly ConnectionWebForm _form;
    private readonly bool _isAsked;

    /// <param name="isAsked">The user asked for it, so it isn't left out for being empty: only the one the form begins with is.</param>
    internal ConnectionWebKey(ConnectionWebForm form, int number, string header, bool isAsked)
    {
        (_form, _isAsked) = (form, isAsked);
        HeaderFieldName = $"{ConnectionSentences.HeaderLabel}, key {number}";
        FieldName = $"Key {number}, hidden";
        RemoveName = $"Take out key {number}";
        Header = header;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SentAs), nameof(Note), nameof(HasNote))]
    public partial string Header { get; set; }

    /// <summary>What the masked field holds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SentAs), nameof(Note), nameof(HasNote))]
    public partial string ValueText { get; set; } = string.Empty;

    /// <summary>In which form it will be sent (AC-16); empty when there is nothing to say.</summary>
    public string SentAs => ConnectionSentences.SentAs(Name, ValueText);

    /// <summary>With what holds for the first one, which the user didn't ask for: it can stay empty.</summary>
    public string Note => _isAsked ? SentAs : $"{SentAs} {ConnectionSentences.KeysHint}".TrimStart();

    public bool HasNote => Note.Length > 0;

    public string DesignId => $"div:form key {HeaderFieldName}";

    public string HeaderFieldName { get; }

    public string FieldName { get; }

    public string RemoveName { get; }

    public ConnectionWebForm Form => _form;

    internal string Name => Header.Trim();

    /// <summary>It had a key that is out of the field: to add the server without it takes the user's Take it out.</summary>
    internal bool IsNeeded { get; private set; }

    /// <summary>Nothing was entered in it, and nothing asked for it: the server needs no key.</summary>
    internal bool IsLeftOut => !_isAsked && !IsNeeded && ValueText.Length == 0 && (Name.Length == 0 || Name == ConnectionHeaderNames.Authorization);

    [RelayCommand]
    private void Remove() => _form.Remove(this);

    partial void OnHeaderChanged(string value) => _form.Changed();

    partial void OnValueTextChanged(string value) => _form.Changed();

    /// <summary>The key as typed, and the field is empty.</summary>
    internal ConnectionNewValue HandOver()
    {
        ConnectionNewValue value = new(Name, new SecretText(ValueText));
        IsNeeded = true;
        ValueText = string.Empty;
        return value;
    }
}

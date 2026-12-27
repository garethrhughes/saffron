using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Connections;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// The address of a web server as the user types it, in the Add form and on a connection's page (feature 0042, AC-2, AC-21), with what the engine reads in it. The
/// engine alone says what an address is; it contacts nothing for that.
/// </summary>
public sealed partial class ConnectionAddressField : ObservableObject
{
    private readonly ConnectionsViewModel _page;

    /// <summary>For the presses that use the address: one made for what was there before a warning isn't one that has read it.</summary>
    private readonly PressesInPlace _presses;

    /// <summary>The text whose warning a press was told of.</summary>
    private string? _warnedOf;

    /// <summary>Why it is refused is told: the user has left the field, pasted into it, or pressed what needs it. Not while they type the first letters.</summary>
    private bool _tells;
    private bool _isSetting;

    /// <summary>The text that <see cref="Web"/> and <see cref="Refused"/> are of.</summary>
    private string _read = string.Empty;

    /// <summary>The last reason that was read out: not again at each letter that leaves it so.</summary>
    private string _said = string.Empty;

    /// <param name="submit">What Enter does in the field.</param>
    internal ConnectionAddressField(ConnectionsViewModel page, string fieldName, string hint, ICommand submit)
    {
        (_page, FieldName, Hint, SubmitCommand) = (page, fieldName, hint, submit);
        _presses = new PressesInPlace(page.Services.Time, page.Services.Keyboard);
    }

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page => _page;

    public string FieldName { get; }

    public string Hint { get; }

    public ICommand SubmitCommand { get; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>What is typed, as Saffron would store and contact it; null when that isn't known, or it is refused. While a new text is looked at it is the last one's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThisComputer), nameof(IsHttp), nameof(TakesKeys), nameof(StoredAs), nameof(HasStoredAs), nameof(ReadsAs), nameof(HasReadsAs), nameof(Warns), nameof(ReadsAsHost), nameof(ReadsAsName))]
    public partial ConnectionWebRow? Web { get; private set; }

    /// <summary>Which part of it can't be used; empty when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRefused))]
    public partial string Refused { get; private set; } = string.Empty;

    public bool IsRefused => Refused.Length > 0;

    /// <summary>Whatever listens on that port gets the calls (AC-17).</summary>
    public bool IsThisComputer => Web is { IsThisComputer: true };

    public bool IsHttp => Web is { IsEncrypted: false };

    public bool TakesKeys => !IsHttp;

    /// <summary>The address Saffron uses, whole, when that isn't what was typed.</summary>
    public string StoredAs => Web is { } web && _read == Text && web.Address != Text.Trim() ? web.Address : string.Empty;

    public bool HasStoredAs => StoredAs.Length > 0;

    /// <summary>The host as it reads, when that is another than the one that is contacted.</summary>
    public string ReadsAs => Web?.ReadableHost is string readable ? ConnectionSentences.HostReadsAs(Web.Host, readable) : string.Empty;

    public bool HasReadsAs => ReadsAs.Length > 0;

    public string ReadsAsHost => Web?.Host ?? string.Empty;

    public string ReadsAsName => Web?.ReadableHost ?? string.Empty;

    /// <summary>Something of the address is to be read before it is used: no button beside it is filled (DQ-296).</summary>
    public bool Warns => HasReadsAs || IsThisComputer;

    /// <summary>Done when what is typed has been looked at.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Raised with every change of the text.</summary>
    internal event Action? Changed;

    partial void OnTextChanged(string oldValue, string newValue)
    {
        if (_isSetting)
        {
            return;
        }

        // A text that comes at once is a paste, and whole. Emptied, it is begun anew.
        _tells = newValue.Length > 0 && (_tells || newValue.Length > (oldValue?.Length ?? 0) + 1);
        OnPropertyChanged(nameof(StoredAs));
        OnPropertyChanged(nameof(HasStoredAs));
        Changed?.Invoke();
        if (newValue.AsSpan().Trim().Length > 0)
        {
            Settled = CheckAsync();
        }
        else
        {
            Web = null;
            Refused = _said = string.Empty;
        }
    }

    /// <summary>The field was left: from now on it is told why the text is refused.</summary>
    internal void Left()
    {
        if (Text.AsSpan().Trim().Length > 0)
        {
            Settled = TellAsync();
        }
    }

    /// <summary>What the text is the address of, asked anew and with the reason told; null when it can't be used, or is another by the time that is known.</summary>
    internal Task<ConnectionWebRow?> TellAsync()
    {
        _tells = true;
        return CheckAsync();
    }

    /// <summary>A press of the button that uses the address begins, by the pointer or by a key.</summary>
    public void PressBegan(bool isPointer) => _presses.Began(this, isPointer);

    /// <summary>It is made, and what it does was asked for.</summary>
    public void PressEnded() => _presses.Ended();

    /// <summary>
    /// For the press that uses the address: what the text is the address of, asked anew. Null too when something of it is to be read first and that wasn't there for a moment
    /// before the press (infosec M-1; review 0003, answer 2): it is shown and said, and the next press, by a user who can have read it, uses the address.
    /// </summary>
    internal async Task<ConnectionWebRow?> UseAsync()
    {
        bool counts = _presses.Counts(this);

        // While a new text is read, what warns is still the last one's.
        bool wasWarned = counts && Warns && _read == Text;
        int moves = _page.Moves;
        ConnectionWebRow? read = await TellAsync().ConfigureAwait(false);
        if (wasWarned || read is null or { IsThisComputer: false, ReadableHost: null })
        {
            return read;
        }

        return await _page.OnUiAsync<ConnectionWebRow?>(() =>
        {
            if (_read == Text && _warnedOf != _read && _page.Moves == moves)
            {
                _warnedOf = _read;
                _page.Announce(Warning);
            }

            return null;
        }).ConfigureAwait(false);
    }

    private string Warning => string.Join(' ', ((string[])[ReadsAs, IsThisComputer ? ConnectionSentences.OnThisComputer : string.Empty]).Where(line => line.Length > 0));

    private Task<ConnectionWebRow?> CheckAsync()
    {
        string text = Text;
        IConnectionSettings settings = _page.Services.Settings;
        return Task.Run(async () =>
        {
            ConnectionAddressCheck check;
            try
            {
                check = await settings.CheckAddressAsync(text.Trim(), CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The page says that it couldn't be done.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
                check = new ConnectionAddressCheck(null, ConnectionSentences.NotDone);
            }

            return await _page.OnUiAsync(() =>
            {
                if (Text != text)
                {
                    return null;
                }

                bool warned = Warns && _read == text;
                _read = text;
                Web = check.Web;
                if (Warns && !warned)
                {
                    _warnedOf = null;
                    _presses.Restart();
                }

                OnPropertyChanged(nameof(StoredAs));
                OnPropertyChanged(nameof(HasStoredAs));
                string refused = check.Web is null && _tells ? check.Refused ?? ConnectionSentences.NotDone : string.Empty;
                Refused = refused;
                if (refused.Length > 0 && refused != _said)
                {
                    _page.Announce(refused);
                }

                _said = refused;

                return check.Web;
            }).ConfigureAwait(false);
        });
    }

    /// <summary>The field holds this now, and nothing is typed.</summary>
    internal void Take(ConnectionWebRow? web)
    {
        _isSetting = true;
        Text = _read = web?.Address ?? string.Empty;
        _isSetting = false;
        _tells = false;
        Refused = _said = string.Empty;
        Web = web;
        Changed?.Invoke();
    }
}

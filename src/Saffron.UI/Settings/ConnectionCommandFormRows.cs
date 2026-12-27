using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>
/// A setting that was taken out of a field and waits for the user's answer (issue #86, AC-38, AC-39). None is chosen beforehand. Its value is here and nowhere
/// on the page.
/// </summary>
public sealed partial class ConnectionSettingOffer : ObservableObject
{
    /// <summary>What can be between an option and its own value, which may be a key.</summary>
    private static readonly char[] OptionEnds = ['=', ' ', '\t'];

    private readonly ConnectionCommandForm _form;

    /// <param name="argument">The setting as an argument, exactly as it would be left.</param>
    /// <param name="isInFront">It stands before the program, where only a shell gives it a meaning: it can't be an argument.</param>
    internal ConnectionSettingOffer(ConnectionCommandForm form, CommandSetting setting, string argument, string value, bool isFromLine, bool isInFront, bool isListed)
    {
        _form = form;
        Page = form.Page;
        Names = [setting.Name];
        Name = setting.Name;
        Argument = argument;
        Value = value;
        IsFromLine = isFromLine;
        Option = setting.First < setting.Place ? setting.WithoutValue[0] : null;
        InPlace = Option is null ? setting.WithoutValue : [.. setting.WithoutValue.Skip(1)];
        CanKeep = !setting.IsRefused && !isListed;
        CanLeave = !isInFront;
        Text = setting.IsRefused ? ConnectionSentences.RefusedSetting(CanLeave)
            : isListed ? ConnectionSentences.ListedSetting(Name)
            : isInFront ? ConnectionSentences.SettingInFront
            : ConnectionSentences.SettingFound;
        Note = string.Join(' ', new[]
        {
            CanKeep && setting.IsQuoted ? ConnectionSentences.QuotesLeftOut : string.Empty,
            CanKeep && value.Any(char.IsWhiteSpace) ? ConnectionSentences.SpacesInValue : string.Empty,
            StaysBefore(setting),
        }.Where(each => each.Length > 0));
        KeepCommand = new RelayCommand(() => _form.Answer(this, SettingAnswer.Keep));
        LeaveCommand = new RelayCommand(() => _form.Answer(this, SettingAnswer.Leave));
        TakeOutCommand = new RelayCommand(() => _form.Answer(this, SettingAnswer.TakeOut));
    }

    /// <summary>
    /// For one or more further on in an argument, or in a word of a line: they can't be told from what stands around them, so the whole of that is left or taken out.
    /// </summary>
    /// <param name="first">The setting the argument begins with, which docker's option can go with; null when it begins with none.</param>
    internal ConnectionSettingOffer(ConnectionCommandForm form, IReadOnlyList<string> names, string argument, bool isFromLine, bool isInFront = false, CommandSetting? first = null)
    {
        _form = form;
        Page = form.Page;
        Names = names;
        Name = ConnectionSentences.Together(names);
        Argument = argument;
        Value = string.Empty;
        IsFromLine = isFromLine;
        Option = first is { First: int option, Place: int place } && option < place ? first.WithoutValue[0] : null;
        InPlace = [];
        CanLeave = !isInFront;
        Text = isInFront ? ConnectionSentences.SettingsInFront(names) : ConnectionSentences.SettingFurtherOn(names);
        Note = isInFront ? string.Empty : $"{(isFromLine ? ConnectionSentences.FurtherOnInWord : ConnectionSentences.FurtherOnInArgument)} {StaysBefore(first)}".TrimEnd();
        KeepCommand = new RelayCommand(() => { }, () => false);
        LeaveCommand = new RelayCommand(() => _form.Answer(this, SettingAnswer.Leave));
        TakeOutCommand = new RelayCommand(() => _form.Answer(this, SettingAnswer.TakeOut));
    }

    private static string StaysBefore(CommandSetting? setting) => setting?.OptionBefore is string option ? ConnectionSentences.OptionStays(option.Split(OptionEnds, 2)[0]) : string.Empty;

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page { get; }

    /// <summary>The setting's name; for more than one in the same argument all of their names.</summary>
    public string Name { get; }

    internal IReadOnlyList<string> Names { get; }

    public string Text { get; }

    /// <summary>For a reader that is told this and nothing of the row: a sentence that doesn't name the setting has its name before it.</summary>
    public string Said => Names.Any(name => Text.Contains(name, StringComparison.Ordinal)) ? Text : ConnectionSentences.SettingSaid(Name, Text);

    /// <summary>The first in its box has no rule over it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRule))]
    public partial bool IsFirst { get; internal set; }

    /// <summary>A rule stands between it and what is over it: in the line's box that is always the line.</summary>
    public bool HasRule => IsFromLine || !IsFirst;

    /// <summary>What goes or stays along with it; empty when there is nothing to say.</summary>
    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    /// <summary>In place of the value, however long it is.</summary>
    public string Hidden { get; } = "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022";

    public bool CanKeep { get; }

    public bool CanLeave { get; }

    public IRelayCommand KeepCommand { get; }

    public IRelayCommand LeaveCommand { get; }

    public IRelayCommand TakeOutCommand { get; }

    public string DesignId => $"div:setting {Name}";

    public string KeepName => $"Keep {Name} in the keychain";

    public string LeaveName => $"Leave {Name} as an argument";

    public string TakeOutName => $"Take out {Name}";

    internal SettingAnswer Answer { get; set; }

    internal bool IsFromLine { get; }

    internal string Argument { get; }

    /// <summary>Emptied once it is handed on.</summary>
    internal string Value { get; set; }

    /// <summary>Docker's option before it, in a word of its own.</summary>
    internal string? Option { get; }

    /// <summary>What stands where it stood while it isn't left there: for docker the name, else nothing.</summary>
    internal IReadOnlyList<string> InPlace { get; }
}

/// <summary>A value that is given along with a command: its name and a masked field (issue #86, AC-43).</summary>
public sealed partial class ConnectionFormValue : ObservableObject
{
    private readonly ConnectionCommandForm _form;

    internal ConnectionFormValue(ConnectionCommandForm form, int number, string? name)
    {
        _form = form;
        FixedName = name;
        NameText = name ?? string.Empty;
        NameFieldName = $"{ConnectionSentences.ValueNameLabel}, value {number}";
        FieldName = name is null ? $"Value {number}, hidden" : $"Value of {name}, hidden";
        RemoveName = name is null ? $"Take out value {number}" : $"Take out {name}";
    }

    /// <summary>The name of the setting it was; null for one that the user names.</summary>
    public string? FixedName { get; }

    public bool AsksName => FixedName is null;

    public bool HasFixedName => FixedName is not null;

    [ObservableProperty]
    public partial string NameText { get; set; }

    /// <summary>What the masked field holds.</summary>
    [ObservableProperty]
    public partial string ValueText { get; set; } = string.Empty;

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page => _form.Page;

    public string DesignId => $"div:form value {NameFieldName}";

    public string NameFieldName { get; }

    public string FieldName { get; }

    public string RemoveName { get; }

    internal string Name => FixedName ?? NameText.Trim();

    public System.Windows.Input.ICommand SubmitCommand => _form.SubmitCommand;

    [RelayCommand]
    private void Remove() => _form.Remove(this);

    partial void OnNameTextChanged(string value) => _form.Changed();

    partial void OnValueTextChanged(string value) => _form.Changed();

    /// <summary>The value, and the field is empty.</summary>
    internal ConnectionNewValue HandOver()
    {
        ConnectionNewValue value = new(Name, new SecretText(ValueText));
        ValueText = string.Empty;
        return value;
    }
}

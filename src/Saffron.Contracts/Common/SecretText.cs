namespace Saffron.Contracts.Common;

/// <summary>A secret on its way from an input field to the keychain. Not a record: a record prints its members.</summary>
public sealed class SecretText(string value)
{
    private readonly string _value = value;

    public bool IsEmpty => _value.Length == 0;

    /// <summary>The only way to read the value. Callers: the secret store, and a provider adapter building a child environment.</summary>
    public string Reveal() => _value;

    public override string ToString() => "[redacted]";
}

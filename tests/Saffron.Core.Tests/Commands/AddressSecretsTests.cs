using System.Text;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>ADR 0081: an address without the user name and password in it, and a reflog without either.</summary>
public sealed class AddressSecretsTests
{
    private const string Ids = "0000000000000000000000000000000000000000 b11a66c6c2da8f57e95d23f78f98be8fea6a2035";

    [Theory]
    [InlineData("pull https://u:p@h/r.git main: Fast-forward", "pull https://h/r.git main: Fast-forward")]
    [InlineData("pull https://token@h/r.git", "pull https://h/r.git")]
    [InlineData("pull HTTP://u:p@h:80/r", "pull HTTP://h:80/r")]
    [InlineData("ssh://git@h/r and ftp://u:p@h", "ssh://h/r and ftp://h")]
    [InlineData("https://u:p@ss@h/r", "https://h/r")]
    [InlineData("https://u:p@h", "https://h")]
    [InlineData("https://u:p's@h/r", "https://h/r")]
    [InlineData("https://u:p\"s@h/r", "https://h/r")]
    [InlineData("https://u:p<s>@h/r", "https://h/r")]
    [InlineData("https://u:p\\s@h/r", "https://h/r")]
    [InlineData("helper::https://u:p@h/r", "helper::https://h/r")]
    [InlineData("https://h/r@v1", "https://h/r@v1")]
    [InlineData("https://h/r?a=b@c", "https://h/r?a=b@c")]
    [InlineData("https://h/r u@h", "https://h/r u@h")]
    [InlineData("git@h:r.git", "git@h:r.git")]
    [InlineData("commit: mail me@h", "commit: mail me@h")]
    [InlineData("://", "://")]
    public void Only_the_user_name_and_password_of_an_address_are_taken_out(string message, string expected)
    {
        string line = $"{Ids} U @ x://a@b <u@h> 1797958262 +1100\t";

        AddressSecrets.OfReflog(Encoding.UTF8.GetBytes(line + message + "\n"))
            .ShouldBe(message == expected ? null : Encoding.UTF8.GetBytes(line + expected + "\n"));
        AddressSecrets.Holds(Encoding.UTF8.GetBytes(message)).ShouldBe(message != expected);
    }

    [Fact]
    public void Every_line_is_kept_and_bytes_that_are_not_utf_8_as_they_are()
    {
        byte[] name = [.. Encoding.UTF8.GetBytes(Ids + " "), 0xE9, 0xFF, .. Encoding.UTF8.GetBytes(" <u@h> 1 +0000\t")];
        byte[] reflog =
        [
            .. name, .. "pull https://u:p@h/r: one\n"u8, .. name[..^1], (byte)'\n', .. name, .. "commit: two\n"u8, .. name, .. "pull https://t@h/r"u8,
        ];

        AddressSecrets.OfReflog(reflog).ShouldBe(
            [.. name, .. "pull https://h/r: one\n"u8, .. name[..^1], (byte)'\n', .. name, .. "commit: two\n"u8, .. name, .. "pull https://h/r"u8]);
    }
}

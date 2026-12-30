using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0056, AC-20a: which files a run that the approving agent allowed is shown empty, and that nothing starts when they can't be listed. What the command then sees is
/// tested against the real sandbox (<c>SecretFileProbeTests</c>), and the listing against a real git (<c>SecretFilesListingTests</c>).
/// </summary>
public sealed class SecretFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-secrets-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly FakeGitTool _git = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(".env")]
    [InlineData(".ENV")]
    [InlineData(".env.local")]
    [InlineData(".env.example")]
    [InlineData(".envrc")]
    [InlineData("server.pem")]
    [InlineData("Server.KEY")]
    [InlineData("signing.pfx")]
    [InlineData("id_rsa")]
    [InlineData("ID_DSA")]
    [InlineData("id_ecdsa")]
    [InlineData("id_ecdsa_sk")]
    [InlineData("id_ed25519")]
    [InlineData("id_ed25519_sk_work")]
    [InlineData("id_rsa_work")]
    [InlineData("id_rsa-old")]
    [InlineData(".netrc")]
    [InlineData("client.p12")]
    [InlineData("release.jks")]
    [InlineData("debug.keystore")]
    [InlineData("putty.PPK")]
    [InlineData("prod.tfvars")]
    [InlineData("terraform.tfstate")]
    [InlineData("terraform.tfstate.backup")]
    [InlineData("id_ed25519.bak")]
    [InlineData("local.settings.json")]
    [InlineData("settings.local.json")]
    [InlineData("config.local.yml")]
    [InlineData("appsettings.Development.json")]
    [InlineData("local_settings.py")]
    [InlineData("app.db")]
    [InlineData("app.db-wal")]
    [InlineData("app.sqlite")]
    [InlineData("app.sqlite3")]
    [InlineData("app.sqlite-journal")]
    [InlineData("App.mdf")]
    [InlineData("App_log.ldf")]
    public void A_name_that_often_holds_a_secret_is_on_the_list(string name) => SecretFiles.IsSecretName(Encoding.UTF8.GetBytes(name)).ShouldBeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("env")]
    [InlineData(".environment")]
    [InlineData("pem")]
    [InlineData("keys.ts")]
    [InlineData("monkey")]
    [InlineData("valid_name")]
    [InlineData("id_card.tsx")]
    [InlineData("id_token.py")]
    [InlineData("id_rsakey")]
    [InlineData("id_rsa.pub")]
    [InlineData("id_ed25519_work.PUB")]

    // An install needs these: a known gap (coordinator's decision, feature 0056).
    [InlineData(".npmrc")]
    [InlineData(".pypirc")]
    [InlineData("local.properties")]
    [InlineData("appsettings.json")]
    [InlineData("settings.json")]
    [InlineData("package.json")]
    [InlineData("local.ts")]
    [InlineData("db.ts")]
    [InlineData("package-lock.json")]
    public void Another_name_isnt(string name) => SecretFiles.IsSecretName(Encoding.UTF8.GetBytes(name)).ShouldBeFalse();

    private const string Certificate = "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n";
    private const string PublicKey = "-----BEGIN PUBLIC KEY-----\nMIIB\n-----END PUBLIC KEY-----\n";

    [Theory]
    [InlineData(Certificate, true)]
    [InlineData(PublicKey, true)]
    [InlineData("# Issuer: CN=Some Root\n" + Certificate + "\n# Label\n" + Certificate + PublicKey, true)]
    [InlineData("-----BEGIN RSA PUBLIC KEY-----\nMIIB\n-----END RSA PUBLIC KEY-----\n", true)]
    [InlineData("-----BEGIN TRUSTED CERTIFICATE-----\nMIIB\n-----END TRUSTED CERTIFICATE-----\n", true)]
    [InlineData("", false)]
    [InlineData("just text\n", false)]
    [InlineData(Certificate + "-----BEGIN PRIVATE KEY-----\nMIIB\n-----END PRIVATE KEY-----\n", false)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----\n" + Certificate, false)]
    [InlineData(Certificate + "-----BEGIN SOMETHING ELSE-----\nMIIB\n", false)]
    [InlineData(Certificate + "-----BEGIN CERTIFICATE", false)]
    [InlineData(Certificate + "-----begin private key-----\nMIIB\n", false)]
    [InlineData(Certificate + "---- BEGIN SSH2 ENCRYPTED PRIVATE KEY ----\nMIIB\n", false)]
    public void Only_blocks_that_are_certificates_or_public_keys_make_a_pem_public(string content, bool isPublic) =>
        SecretFiles.IsPublicPem(Encoding.UTF8.GetBytes(content)).ShouldBe(isPublic);

    private string Work => Path.Combine(_root, "work");

    private RepositoryFacts Facts => new(Work, Path.Combine(Work, ".git"), Path.Combine(Work, ".git"), "sub", "main", null);

    private async Task<CommandResult> RunAsync(SecretFiles? secrets)
    {
        Directory.CreateDirectory(Work);
        CommandRunner runner = new(_sandbox, NullLogger.Instance);
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with { SecretFiles = secrets };
        return await runner.RunAsync(policy, "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);
    }

    [Fact]
    public async Task The_sandbox_is_given_the_path_of_every_committed_file_of_the_work_tree()
    {
        _git.CommittedPaths = new CommittedPaths(CommittedPathsState.Listed, ["sub/.env.example", "a.txt"], NotText: 0);

        await RunAsync(new SecretFiles(_git, Facts));

        _sandbox.Started.ShouldHaveSingleItem().CommittedFiles!.Order(StringComparer.Ordinal).ShouldBe([Path.Combine(Work, "a.txt"), Path.Combine(Work, "sub/.env.example")]);
    }

    /// <summary>With no commit nothing is known to be the project's own: every file of such a name is hidden.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_commit_or_a_repository_nothing_counts_as_committed(bool repository)
    {
        CommandResult result = await RunAsync(new SecretFiles(_git, repository ? Facts : null));

        (result.ExitCode, _sandbox.Started.ShouldHaveSingleItem().CommittedFiles?.Count).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData(CommittedPathsState.Late)]
    [InlineData(CommittedPathsState.Cut)]
    [InlineData(CommittedPathsState.Failed)]
    public async Task A_list_that_isnt_whole_starts_nothing(CommittedPathsState state)
    {
        _git.CommittedPaths = CommittedPaths.None(state);

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.SandboxFailure, result.IsError, _sandbox.Started.Count).ShouldBe((SandboxReasons.SecretFilesUnlisted, true, 0));
        result.ForModel.ShouldStartWith("Saffron didn't run this command: it couldn't list");
    }

    [Fact]
    public async Task A_sandbox_that_cant_hide_files_starts_nothing()
    {
        _sandbox.HidesSecretFiles = false;

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.SandboxFailure, _sandbox.Started.Count).ShouldBe((SandboxReasons.SecretFilesUnlisted, 0));
    }

    [Fact]
    public async Task A_run_whose_policy_doesnt_ask_lists_nothing_and_starts()
    {
        _git.CommittedPaths = CommittedPaths.None(CommittedPathsState.Failed);
        _sandbox.HidesSecretFiles = false;

        CommandResult result = await RunAsync(null);

        (result.ExitCode, _sandbox.Started.ShouldHaveSingleItem().CommittedFiles).ShouldBe((0, null));
    }

    [Fact]
    public async Task How_many_were_hidden_is_returned_beside_the_output()
    {
        _sandbox.SecretFilesHidden = 3;

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.SecretFilesHidden, result.ForModel).ShouldBe((3, "ran"));
    }

    /// <summary>The self-test isn't the run: it lists nothing, and fails for nothing of it.</summary>
    [Fact]
    public async Task The_self_test_is_started_without_it()
    {
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with { SecretFiles = new SecretFiles(_git, Facts) };
        Directory.CreateDirectory(Work);

        await new CommandRunner(_sandbox, NullLogger.Instance).CheckedAsync(() => (policy, []));

        _sandbox.Started.ShouldHaveSingleItem().SecretFiles.ShouldBeNull();
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Diagnostics;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0054, AC-1: everything bwrap is told of a command on Linux, from Core's own policy through the sandbox's resolving to
/// the last argument, the wrapper's whole text among them. <see cref="SandboxArgumentsTests"/> starts from a policy written by hand.
/// Every expected value is written out here, never read from the code, so a change to any of them is a change to what a command gets.
/// It goes through what <see cref="LinuxCommandSandbox.Start"/> does before and after it looks at the host's sockets and git folders, on real
/// folders and without starting anything, so it runs on a Mac too. Not held: that look, the resolver file, and bwrap itself, which its probes hold on Linux.
/// </summary>
public sealed class CommandGoldenTests : IDisposable
{
    /// <summary>What Saffron's outer shell runs.</summary>
    private const string Wrapper =
        """
        exec 3>&2 2>/dev/null
        printf "\nSAFFRON-START\n" >&3
        trap : HUP INT QUIT USR1 USR2 ALRM TERM
        trap "" PIPE
        d=(/usr/bin/env --default-signal)
        "${d[@]}" /bin/true || d=()
        "${d[@]}" /bin/bash -c "$1" "$0" "${@:2}" 2>&3
        s=$?
        printf "\nSAFFRON-EXIT:%s\n" "$s" >&3
        exit "$s"

        """;

    /// <summary>What the command's own shell runs.</summary>
    private const string CommandShell =
        """
        exec 3>&2 2>&1; unset RUST_SIGPIPE
        trap 'trap "" PIPE; if [ -e /dev/fd/10 ]; then printf "\nSAFFRON-CWD:%s\n" "$PWD" 2>/dev/null >&10; else printf "\nSAFFRON-CWD:%s\n" "$PWD" 2>/dev/null >&3; fi' EXIT
        trap 'exit 129' HUP; trap 'exit 130' INT; trap 'exit 131' QUIT; trap 'exit 138' USR1; trap 'exit 140' USR2; trap 'exit 142' ALRM; trap 'exit 143' TERM
        cd -- "$1" 2>/dev/null || cd -- "$2" || exit 125
        { eval "$3"; } 3>&-

        """;

    private const string Command = "echo hi";

    /// <summary>Resolved through its links, as a Mac's temporary folder is reached through one; written <c>{root}</c> below.</summary>
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-golden-").FullName)!;

    private readonly LinuxCommandSandbox _sandbox;

    public CommandGoldenTests()
    {
        Directory.CreateDirectory(Data);
        HostSocketSources sources = HostSocketSources.System with { Files = _ => new SharedFolder(), SharedFolderCandidates = ["/var/tmp"] };
        RegistryForwarder forwarder = new("/opt/saffron/Saffron", ["/opt/saffron/Saffron.dll"], ["/opt/saffron"]);
        _sandbox = new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, sources, landlockAbi: 0, wrapper: null, forwarder)
        {
            AccountHomeDirectory = null,
            Resolver = policy => policy.Network ? policy with { Files = [.. policy.Files, new SandboxFile("/run/systemd/resolve/stub-resolv.conf", "nameserver 127.0.0.53\n")] } : policy,
        };
    }

    private string Home => Path.Combine(_root, "home");

    private string Data => Path.Combine(Home, ".local", "share", "saffron");

    private string Project => Path.Combine(Home, "code", "proj");

    private string ProjectGit => Path.Combine(Project, ".git");

    private string WorktreeGit => Path.Combine(ProjectGit, "worktrees", "t");

    private string Tree => Path.Combine(Data, "worktrees", "p", "t");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_worktree_with_its_config_hidden_and_the_runtimes_stubs_ignored()
    {
        ComposedRun run = Run(WithStubs(Worktree()), Tree);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --bind {root}/home/.local/share/saffron/worktrees/p/t {root}/home/.local/share/saffron/worktrees/p/t
            --ro-bind {root}/home/code/proj/.git {root}/home/code/proj/.git
            --ro-bind {root}/home/code/proj/.git/worktrees/t {root}/home/code/proj/.git/worktrees/t
            --ro-bind {root}/home/.local/share/saffron/worktrees/p/t/.git {root}/home/.local/share/saffron/worktrees/p/t/.git
            --ro-bind-data 50 {root}/home/code/proj/.git/config
            --ro-bind-data 51 /run/saffron-git-excludes
            --chdir {root}/home/.local/share/saffron/worktrees/p/t
            --clearenv
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_NOLOGO 1
            --setenv GIT_CEILING_DIRECTORIES {root}/home/.local/share/saffron/worktrees/p
            --setenv GIT_CONFIG_COUNT 8
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_KEY_7 core.excludesFile
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_CONFIG_VALUE_7 /run/saffron-git-excludes
            --setenv GIT_DIR {root}/home/code/proj/.git/worktrees/t
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/.local/share/saffron/worktrees/p/t
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH /usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --seccomp 42
            --
            """, Tree));
        Files(run).ShouldBe(
        [
            "{root}/home/code/proj/.git/config=[core]\n\trepositoryformatversion = 0\n\tbare = false\n",
            "/run/saffron-git-excludes=/.env\n/sub/.npmrc\n",
        ]);
    }

    [Fact]
    public void The_scratchpad()
    {
        string scratch = Folder(Data, "scratchpad", "t");

        ComposedRun run = Run(CommandPolicy.For(scratch, [], Home, Data, null, null), scratch);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --bind {root}/home/.local/share/saffron/scratchpad/t {root}/home/.local/share/saffron/scratchpad/t
            --chdir {root}/home/.local/share/saffron/scratchpad/t
            --clearenv
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_NOLOGO 1
            --setenv GIT_CEILING_DIRECTORIES {root}/home/.local/share/saffron/scratchpad
            --setenv GIT_CONFIG_COUNT 7
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_DIR {root}/home/.local/share/saffron/no-git-repository
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/.local/share/saffron/scratchpad/t
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH /usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --seccomp 42
            --
            """, scratch));
        Files(run).ShouldBeEmpty();
    }

    /// <summary>The <c>/tmp</c> a thread's agents share takes the empty one's place, and nothing else changes.</summary>
    [Fact]
    public void An_agents_command_with_the_threads_kept_tmp()
    {
        string scratch = Folder(Data, "scratchpad", "t");
        IReadOnlyList<string> arguments = CommandRunner.Arguments(_sandbox.Platform, scratch, scratch, Command);
        ComposedRun run = Composed(CommandPolicy.For(scratch, [], Home, Data, null, null), arguments);

        ComposedRun kept = LinuxCommandSandbox.WithTemporary(run, Path.Combine(Data, "tmp", "t"), new RunDescriptors(42, [], []), "/bin/bash", arguments);

        Shown(kept).ShouldBe(Shown(run).Replace("<--tmpfs>\n</tmp>\n", "<--bind>\n<{root}/home/.local/share/saffron/tmp/t>\n</tmp>\n", StringComparison.Ordinal));
        Shown(kept).ShouldNotBe(Shown(run));
    }

    [Fact]
    public void A_project_in_a_subfolder_of_its_repository()
    {
        Repository();
        string sub = Folder(Project, "sub");
        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(sub, [ProjectGit], Home, Data, ProjectGit, Project), ProjectGit);

        ComposedRun run = Run(policy, sub);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --ro-bind {root}/home/code/proj {root}/home/code/proj
            --bind {root}/home/code/proj/sub {root}/home/code/proj/sub
            --ro-bind {root}/home/code/proj/.git {root}/home/code/proj/.git
            --ro-bind-data 50 {root}/home/code/proj/.git/config
            --chdir {root}/home/code/proj/sub
            --clearenv
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_NOLOGO 1
            --setenv GIT_CEILING_DIRECTORIES {root}/home/code
            --setenv GIT_CONFIG_COUNT 7
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_DIR {root}/home/code/proj/.git
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/code/proj
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH /usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --seccomp 42
            --
            """, sub));
        Files(run).ShouldBe(["{root}/home/code/proj/.git/config=[core]\n\trepositoryformatversion = 0\n\tbare = false\n"]);
    }

    [Fact]
    public void A_toolchain_folder_goes_ahead_of_the_search_path()
    {
        string scratch = Folder(Data, "scratchpad", "t");
        Toolchain();

        ComposedRun run = Run(CommandPolicy.For(scratch, [], Home, Data, null, null, [Path.Combine(Home, ".dotnet")]), scratch);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --ro-bind {root}/home/.dotnet {root}/home/.dotnet
            --perms 0700
            --dir /run/saffron/home
            --perms 0700
            --dir /run/saffron/runtime
            --bind {root}/home/.local/share/saffron/scratchpad/t {root}/home/.local/share/saffron/scratchpad/t
            --tmpfs {root}/home/.dotnet/corefx
            --chdir {root}/home/.local/share/saffron/scratchpad/t
            --clearenv
            --setenv DOTNET_CLI_HOME /run/saffron/home
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_GENERATE_ASPNET_CERTIFICATE false
            --setenv DOTNET_NOLOGO 1
            --setenv DOTNET_ROOT {root}/home/.dotnet
            --setenv GIT_CEILING_DIRECTORIES {root}/home/.local/share/saffron/scratchpad
            --setenv GIT_CONFIG_COUNT 7
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_DIR {root}/home/.local/share/saffron/no-git-repository
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/.local/share/saffron/scratchpad/t
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH {root}/home/.dotnet:/usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --setenv XDG_RUNTIME_DIR /run/saffron/runtime
            --seccomp 42
            --
            """, scratch));
        Files(run).ShouldBeEmpty();
    }

    [Fact]
    public void A_network_run_with_the_runtimes_stubs_ignored()
    {
        ComposedRun run = Run(WithStubs(Worktree()) with { Network = true }, Tree);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --share-net
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --bind {root}/home/.local/share/saffron/worktrees/p/t {root}/home/.local/share/saffron/worktrees/p/t
            --ro-bind {root}/home/code/proj/.git {root}/home/code/proj/.git
            --ro-bind {root}/home/code/proj/.git/worktrees/t {root}/home/code/proj/.git/worktrees/t
            --ro-bind {root}/home/.local/share/saffron/worktrees/p/t/.git {root}/home/.local/share/saffron/worktrees/p/t/.git
            --ro-bind-data 50 {root}/home/code/proj/.git/config
            --ro-bind-data 51 /run/saffron-git-excludes
            --ro-bind-data 52 /run/systemd/resolve/stub-resolv.conf
            --chdir {root}/home/.local/share/saffron/worktrees/p/t
            --clearenv
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_NOLOGO 1
            --setenv GIT_CEILING_DIRECTORIES {root}/home/.local/share/saffron/worktrees/p
            --setenv GIT_CONFIG_COUNT 8
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_KEY_7 core.excludesFile
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_CONFIG_VALUE_7 /run/saffron-git-excludes
            --setenv GIT_DIR {root}/home/code/proj/.git/worktrees/t
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/.local/share/saffron/worktrees/p/t
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH /usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --seccomp 42
            --
            """, Tree));
        Files(run).ShouldBe(
        [
            "{root}/home/code/proj/.git/config=[core]\n\trepositoryformatversion = 0\n\tbare = false\n",
            "/run/saffron-git-excludes=/.env\n/sub/.npmrc\n",
            "/run/systemd/resolve/stub-resolv.conf=nameserver 127.0.0.53\n",
        ]);
    }

    [Fact]
    public void A_run_with_registry_access()
    {
        string scratch = Folder(Data, "scratchpad", "t");

        ComposedRun run = Run(RegistrySandbox.WithProxy(CommandPolicy.For(scratch, [], Home, Data, null, null), "/run/user/1/saffron/registry-ab.sock"), scratch);

        Shown(run).ShouldBe(Expected(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --ro-bind /opt/saffron /opt/saffron
            --bind {root}/home/.local/share/saffron/scratchpad/t {root}/home/.local/share/saffron/scratchpad/t
            --ro-bind /run/user/1/saffron/registry-ab.sock /run/saffron/registry.sock
            --chdir {root}/home/.local/share/saffron/scratchpad/t
            --clearenv
            --setenv DOTNET_EnableDiagnostics 0
            --seccomp 42
            -- /opt/saffron/Saffron /opt/saffron/Saffron.dll
            --saffron-forward
            DOTNET_CLI_TELEMETRY_OPTOUT=1
            DOTNET_CLI_USE_MSBUILD_SERVER=0
            DOTNET_NOLOGO=1
            GIT_CEILING_DIRECTORIES={root}/home/.local/share/saffron/scratchpad
            GIT_CONFIG_COUNT=7
            GIT_CONFIG_KEY_0=core.hooksPath
            GIT_CONFIG_KEY_1=core.fsmonitor
            GIT_CONFIG_KEY_2=submodule.recurse
            GIT_CONFIG_KEY_3=gc.auto
            GIT_CONFIG_KEY_4=maintenance.auto
            GIT_CONFIG_KEY_5=protocol.allow
            GIT_CONFIG_KEY_6=credential.helper
            GIT_CONFIG_VALUE_0=/dev/null
            GIT_CONFIG_VALUE_1=false
            GIT_CONFIG_VALUE_2=false
            GIT_CONFIG_VALUE_3=0
            GIT_CONFIG_VALUE_4=false
            GIT_CONFIG_VALUE_5=never
            GIT_CONFIG_VALUE_6=
            GIT_DIR={root}/home/.local/share/saffron/no-git-repository
            GIT_OPTIONAL_LOCKS=0
            GIT_TERMINAL_PROMPT=0
            GIT_WORK_TREE={root}/home/.local/share/saffron/scratchpad/t
            HOME={root}/home
            HTTPS_PROXY=http://127.0.0.1:39119
            HTTP_PROXY=http://127.0.0.1:39119
            LANG=C.UTF-8
            MSBUILDDISABLENODEREUSE=1
            NO_PROXY=localhost,127.0.0.1,::1
            PATH=/usr/local/bin:/usr/bin:/bin
            SAFFRON_SANDBOX=1
            TERM=dumb
            TMPDIR=/tmp
            http_proxy=http://127.0.0.1:39119
            https_proxy=http://127.0.0.1:39119
            no_proxy=localhost,127.0.0.1,::1
            npm_config_https_proxy=http://127.0.0.1:39119
            npm_config_proxy=http://127.0.0.1:39119
            --
            """, scratch));
        Files(run).ShouldBeEmpty();
    }

    [Fact]
    public void The_self_test()
    {
        // As the engine makes its policy, and the runner its arguments: the script itself is the sandbox's own, and stood in for.
        string check = Folder(Data, "sandbox-check");
        Toolchain();
        SandboxPolicy policy = CommandPolicy.For(check, [], Home, Data, null, null, [Path.Combine(Home, ".dotnet")], [Path.Combine(Home, ".runtime")], [Project]);

        ComposedRun run = Composed(policy, ["-c", "SCRIPT", "saffron-check", "/hidden"]);

        Shown(run).ShouldBe(Text(
            """
            --unshare-all
            --die-with-parent
            --new-session
            --ro-bind / /
            --dev /dev
            --proc /proc
            --tmpfs /tmp
            --tmpfs /run
            --tmpfs /var/tmp
            --tmpfs /mnt
            --tmpfs /srv
            --tmpfs /media
            --tmpfs {root}/home
            --tmpfs {root}/home/.local/share/saffron
            --ro-bind {root}/home/.dotnet {root}/home/.dotnet
            --perms 0700
            --dir /run/saffron/home
            --perms 0700
            --dir /run/saffron/runtime
            --bind {root}/home/.local/share/saffron/sandbox-check {root}/home/.local/share/saffron/sandbox-check
            --tmpfs {root}/home/.dotnet/corefx
            --chdir {root}/home/.local/share/saffron/sandbox-check
            --clearenv
            --setenv DOTNET_CLI_HOME /run/saffron/home
            --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1
            --setenv DOTNET_CLI_USE_MSBUILD_SERVER 0
            --setenv DOTNET_GENERATE_ASPNET_CERTIFICATE false
            --setenv DOTNET_NOLOGO 1
            --setenv DOTNET_ROOT {root}/home/.dotnet
            --setenv GIT_CEILING_DIRECTORIES {root}/home/.local/share/saffron
            --setenv GIT_CONFIG_COUNT 7
            --setenv GIT_CONFIG_KEY_0 core.hooksPath
            --setenv GIT_CONFIG_KEY_1 core.fsmonitor
            --setenv GIT_CONFIG_KEY_2 submodule.recurse
            --setenv GIT_CONFIG_KEY_3 gc.auto
            --setenv GIT_CONFIG_KEY_4 maintenance.auto
            --setenv GIT_CONFIG_KEY_5 protocol.allow
            --setenv GIT_CONFIG_KEY_6 credential.helper
            --setenv GIT_CONFIG_VALUE_0 /dev/null
            --setenv GIT_CONFIG_VALUE_1 false
            --setenv GIT_CONFIG_VALUE_2 false
            --setenv GIT_CONFIG_VALUE_3 0
            --setenv GIT_CONFIG_VALUE_4 false
            --setenv GIT_CONFIG_VALUE_5 never
            --setenv GIT_CONFIG_VALUE_6 ''
            --setenv GIT_DIR {root}/home/.local/share/saffron/no-git-repository
            --setenv GIT_OPTIONAL_LOCKS 0
            --setenv GIT_TERMINAL_PROMPT 0
            --setenv GIT_WORK_TREE {root}/home/.local/share/saffron/sandbox-check
            --setenv HOME {root}/home
            --setenv LANG C.UTF-8
            --setenv MSBUILDDISABLENODEREUSE 1
            --setenv PATH {root}/home/.dotnet:/usr/local/bin:/usr/bin:/bin
            --setenv SAFFRON_SANDBOX 1
            --setenv TERM dumb
            --setenv TMPDIR /tmp
            --setenv XDG_RUNTIME_DIR /run/saffron/runtime
            --seccomp 42
            --
            """, "/bin/bash", "-c", "SCRIPT", "saffron-check", "/hidden"));
        Files(run).ShouldBeEmpty();
    }

    // --- the policies

    private void Repository()
    {
        Directory.CreateDirectory(WorktreeGit);
        File.WriteAllText(Path.Combine(ProjectGit, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = false\n[remote \"origin\"]\n\turl = https://u:SECRET@h/r\n");
    }

    private SandboxPolicy Worktree()
    {
        Repository();
        Folder(Tree, "sub");
        File.WriteAllText(Path.Combine(Tree, ".git"), "gitdir: " + WorktreeGit + "\n");
        return CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(Tree, [WorktreeGit, ProjectGit, Path.Combine(Tree, ".git")], Home, Data, WorktreeGit, Tree), ProjectGit);
    }

    private SandboxPolicy WithStubs(SandboxPolicy policy)
    {
        string[] stubs = [Path.Combine(Tree, "sub", ".npmrc"), Path.Combine(Tree, ".env")];
        foreach (string stub in stubs)
        {
            File.WriteAllText(stub, string.Empty);
        }

        return CommandPolicy.IgnoringRuntimeStubs(policy, stubs);
    }

    private void Toolchain()
    {
        string dotnet = Folder(Home, ".dotnet");
        Folder(dotnet, "corefx");
        File.WriteAllText(Path.Combine(dotnet, "dotnet"), "#!/bin/sh\n");
        File.SetUnixFileMode(Path.Combine(dotnet, "dotnet"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string Folder(params string[] steps) => Directory.CreateDirectory(Path.Combine(steps)).FullName;

    // --- the run

    private ComposedRun Run(SandboxPolicy policy, string start) => Composed(policy, CommandRunner.Arguments(_sandbox.Platform, start, start, Command));

    private ComposedRun Composed(SandboxPolicy policy, IReadOnlyList<string> arguments)
    {
        PlannedRun plan = _sandbox.PlanOf(policy);
        HostFindings nothing = new([], [], [], [], new Dictionary<string, int>());
        RunDescriptors descriptors = new(42, [.. plan.Policy.Files.Select((_, index) => 50 + index)], [.. plan.MaskedFiles.Select((_, index) => 60 + index)]);
        return _sandbox.Composed(plan, LinuxCommandSandbox.SharedFolders(HostSocketSources.System with { Files = _ => new SharedFolder(), SharedFolderCandidates = ["/var/tmp"] }), nothing, descriptors, "/bin/bash", arguments);
    }

    // --- what is compared: one argument a line, each told apart from a line break inside one

    private string Shown(ComposedRun run) => string.Join('\n', run.Arguments.Select(Quoted));

    private string[] Files(ComposedRun run) => [.. run.Policy.Files.Select(file => (file.Path + "=" + file.Content).Replace(_root, "{root}", StringComparison.Ordinal))];

    private string Quoted(string argument) => "<" + argument.Replace(_root, "{root}", StringComparison.Ordinal) + ">";

    private string Expected(string options, string start) =>
        Text(options, "/bin/bash", "-c", Wrapper, "saffron", CommandShell, start, start, Command);

    /// <summary>
    /// <paramref name="options"/>, its words apart (<c>''</c>: an empty one), then <paramref name="program"/>, whole. The other drives' folders
    /// are hidden only where the computer has them.
    /// </summary>
    private string Text(string options, params string[] program) =>
        string.Join('\n', options.Split('\n')
            .Where(line => line is not ("--tmpfs /mnt" or "--tmpfs /srv" or "--tmpfs /media") || Directory.Exists(line["--tmpfs ".Length..]))
            .SelectMany(line => line.Split(' ')).Select(word => word == "''" ? string.Empty : word).Concat(program).Select(Quoted));

    /// <summary>A host whose <c>/var/tmp</c> is a folder, and nothing else is looked at.</summary>
    private sealed class SharedFolder : IHostFiles
    {
        public uint User => 1000;

        public EntryStat? Lstat(string path) => path == "/var/tmp" ? new EntryStat(8, 1, 1, 2, 0x4000 | 0x3FF) : throw new NotSupportedException(path);

        public EntryStat? Lstat(byte[] path) => throw new NotSupportedException();

        public string? Resolved(string folder) => throw new NotSupportedException(folder);

        public EntryStat? Blocking(string path) => throw new NotSupportedException(path);

        public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder) => throw new NotSupportedException(folder);
    }
}

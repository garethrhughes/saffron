using Microsoft.Extensions.Logging;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Storage;

namespace Saffron.Core.Hosting;

/// <summary>
/// What the user is told once about this computer (R-056, ADR 0046). When the sandbox reports user namespaces off and
/// AppArmor's restriction is the cause, the notice is raised; it stays until the user dismisses it, which is kept as a
/// setting so it never comes back on this data folder. A notice raised but not dismissed is not kept: the next refusal
/// after a restart raises it again. The agent's refusal is not changed by any of this.
/// </summary>
internal sealed partial class MachineNotices(IThreadStore store, TimeProvider time, Func<bool>? appArmorRestricts, string? profileFile, ILogger<MachineNotices> logger)
{
    private const string NamespacesKey = "notice.user_namespaces_restricted.dismissed";

    private readonly Lock _gate = new();
    private bool _dismissed;
    private MachineNotice? _current;

    /// <summary>Raised after <see cref="Current"/> changed.</summary>
    public event Action? Changed;

    public MachineNotice? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        bool dismissed = await store.ReadSettingAsync(NamespacesKey, cancellationToken).ConfigureAwait(false) is not null;
        lock (_gate)
        {
            _dismissed = dismissed;
        }
    }

    /// <summary>Called with every reason the sandbox gave for not running a command.</summary>
    public void SandboxRefused(string reason)
    {
        if (reason != SandboxReasons.NamespacesOff)
        {
            return;
        }

        lock (_gate)
        {
            if (_dismissed || _current is not null)
            {
                return;
            }
        }

        // Read outside the lock: it is a file in /proc.
        if (appArmorRestricts?.Invoke() != true)
        {
            return;
        }

        lock (_gate)
        {
            if (_dismissed || _current is not null)
            {
                return;
            }

            _current = new MachineNotice(MachineNoticeKind.UserNamespacesRestricted, profileFile);
        }

        NoticeRaised(logger, nameof(MachineNoticeKind.UserNamespacesRestricted), profileFile is not null);
        Changed?.Invoke();
    }

    public async Task DismissAsync(MachineNoticeKind kind, CancellationToken cancellationToken)
    {
        if (kind != MachineNoticeKind.UserNamespacesRestricted)
        {
            return;
        }

        lock (_gate)
        {
            if (_current?.Kind != kind)
            {
                return;
            }
        }

        await store.WriteAsync(new WriteCommand([new SetSetting(NamespacesKey, "true", time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _dismissed = true;
            _current = null;
        }

        NoticeDismissed(logger, nameof(MachineNoticeKind.UserNamespacesRestricted));
        Changed?.Invoke();
    }

    [LoggerMessage(EventId = 1076, Level = LogLevel.Information, Message = "Machine notice raised: {Kind}; profile shipped {HasProfile}")]
    private static partial void NoticeRaised(ILogger logger, string kind, bool hasProfile);

    [LoggerMessage(EventId = 1077, Level = LogLevel.Information, Message = "Machine notice dismissed: {Kind}")]
    private static partial void NoticeDismissed(ILogger logger, string kind);
}

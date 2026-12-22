using Xunit;

namespace Saffron.Platform.Linux.Tests.Notifications;

/// <summary>
/// The tests that touch GLib's default main context, which the process has one of: GirCore takes it for a moment as it lets an
/// object go, so they run one at a time and beside no other test.
/// </summary>
[CollectionDefinition(nameof(GLibMainContext), DisableParallelization = true)]
public sealed class GLibMainContext;

using Saffron.Core.Commands.Registry;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>Feature 0056, AC-20b, AC-23a and AC-30b: sites made to receive data, hosts many people share, and which names count as one site.</summary>
public sealed class KnownSitesTests
{
    [Theory]
    [InlineData("webhook.site", ReceivingKind.RequestCatcher)]
    [InlineData("abc123.oast.fun", ReceivingKind.RequestCatcher)]
    [InlineData("eo1.m.pipedream.net", ReceivingKind.RequestCatcher)]
    [InlineData("pastebin.com", ReceivingKind.PasteOrFileDrop)]
    [InlineData("transfer.sh", ReceivingKind.PasteOrFileDrop)]
    [InlineData("litterbox.catbox.moe", ReceivingKind.PasteOrFileDrop)]
    [InlineData("a1b2.ngrok-free.app", ReceivingKind.Tunnel)]
    [InlineData("x-y-z.trycloudflare.com", ReceivingKind.Tunnel)]
    [InlineData("hooks.slack.com", ReceivingKind.ChatWebhook)]
    [InlineData("discord.com", ReceivingKind.ChatWebhook)]
    [InlineData("contoso.webhook.office.com", ReceivingKind.ChatWebhook)]
    [InlineData("name-8080.app.github.dev", ReceivingKind.Tunnel)]
    [InlineData("x.interactsh.com", ReceivingKind.RequestCatcher)]
    [InlineData("requestrepo.com", ReceivingKind.RequestCatcher)]
    [InlineData("webhook-test.com", ReceivingKind.RequestCatcher)]
    [InlineData("paste.debian.net", ReceivingKind.PasteOrFileDrop)]
    public void A_site_made_to_receive_data_is_known_with_every_name_under_it(string site, ReceivingKind kind) => KnownSites.Receiving(site).ShouldBe(kind);

    [Theory]
    [InlineData("notwebhook.site")]
    [InlineData("webhook.site.example.com")]
    [InlineData("slack.com")]
    [InlineData("downloads.slack-edge.com")]
    [InlineData("office.com")]
    [InlineData("site")]

    // Homes of real downloads, which are shared hosts and no more.
    [InlineData("github.com")]
    [InlineData("www.dropbox.com")]
    [InlineData("drive.google.com")]
    [InlineData("mega.nz")]
    [InlineData("ngrok.com")]
    [InlineData("github.dev")]
    [InlineData("debian.net")]
    [InlineData("nodejs.org")]
    [InlineData("example.com")]
    public void Another_site_isnt(string site) => KnownSites.Receiving(site).ShouldBeNull();

    [Theory]
    [InlineData("github.com")]
    [InlineData("codeload.github.com")]
    [InlineData("raw.githubusercontent.com")]
    [InlineData("gitlab.com")]
    [InlineData("someone.github.io")]
    [InlineData("bucket.s3.eu-west-1.amazonaws.com")]
    [InlineData("storage.googleapis.com")]
    [InlineData("dl.dropboxusercontent.com")]
    [InlineData("cdn.jsdelivr.net")]
    [InlineData("huggingface.co")]
    [InlineData("registry-1.docker.io")]
    [InlineData("eu.gcr.io")]
    [InlineData("europe-docker.pkg.dev")]
    [InlineData("public.ecr.aws")]
    [InlineData("gitea.com")]
    public void A_shared_host_is_known_with_every_name_under_it(string site) => KnownSites.IsShared(site).ShouldBeTrue();

    [Theory]
    [InlineData("nodejs.org")]
    [InlineData("notgithub.com")]
    [InlineData("github.com.example.org")]
    [InlineData("download.docker.com")]
    [InlineData("ecr.aws")]

    // A country's second level is no host: a site under it is its owner's.
    [InlineData("example.co.uk")]
    public void A_site_of_one_owner_isnt_shared(string site) => KnownSites.IsShared(site).ShouldBeFalse();

    /// <summary>An entry that isn't canonical would never match.</summary>
    [Fact]
    public void Every_entry_is_a_canonical_name_that_could_be_asked_for_and_is_there_once()
    {
        string[] all = [.. KnownSites.ReceivingSites.Keys, .. KnownSites.SharedHosts];

        all.ShouldAllBe(entry => SiteNames.Check(new[] { entry }).Sites != null && RegistryHosts.Canonical(entry) == entry);
        KnownSites.SharedHosts.Distinct(StringComparer.Ordinal).Count().ShouldBe(KnownSites.SharedHosts.Count);
    }

    [Fact]
    public void Every_kind_has_sites() => KnownSites.ReceivingSites.Values.Distinct().Count().ShouldBe(Enum.GetValues<ReceivingKind>().Length);

    /// <summary>What the user's own list begins with is never refused as a site that receives.</summary>
    [Fact]
    public void No_registry_of_the_defaults_is_in_either_list() =>
        RegistryHosts.Defaults.ShouldAllBe(host => KnownSites.Receiving(host) == null && !KnownSites.IsShared(host));

    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("a.example.com", "example.com")]
    [InlineData("x.y.z.example.com", "example.com")]
    [InlineData("example.co.uk", "example.co.uk")]
    [InlineData("a.b.example.co.uk", "example.co.uk")]
    [InlineData("a.example.com.au", "example.com.au")]
    [InlineData("someone.github.io", "someone.github.io")]
    [InlineData("x.someone.github.io", "someone.github.io")]
    [InlineData("other.github.io", "other.github.io")]
    [InlineData("app.someone.workers.dev", "someone.workers.dev")]
    [InlineData("proj.supabase.co", "proj.supabase.co")]
    [InlineData("db.proj.supabase.co", "proj.supabase.co")]
    [InlineData("supabase.co", "supabase.co")]
    [InlineData("acct.blob.core.windows.net", "acct.blob.core.windows.net")]
    [InlineData("other.blob.core.windows.net", "other.blob.core.windows.net")]
    [InlineData("x.acct.blob.core.windows.net", "acct.blob.core.windows.net")]
    [InlineData("blob.core.windows.net", "blob.core.windows.net")]
    [InlineData("bucket.s3.amazonaws.com", "bucket.s3.amazonaws.com")]
    [InlineData("my.bucket.s3.amazonaws.com", "bucket.s3.amazonaws.com")]
    [InlineData("s3.amazonaws.com", "s3.amazonaws.com")]
    [InlineData("bucket.s3.eu-west-1.amazonaws.com", "bucket.s3.eu-west-1.amazonaws.com")]
    [InlineData("my.bucket.s3.eu-west-1.amazonaws.com", "bucket.s3.eu-west-1.amazonaws.com")]
    [InlineData("s3.eu-west-1.amazonaws.com", "s3.eu-west-1.amazonaws.com")]
    [InlineData("x.execute-api.eu-west-1.amazonaws.com", "eu-west-1.amazonaws.com")]
    [InlineData("bucket.nyc3.digitaloceanspaces.com", "bucket.nyc3.digitaloceanspaces.com")]
    [InlineData("x.bucket.nyc3.digitaloceanspaces.com", "bucket.nyc3.digitaloceanspaces.com")]
    [InlineData("nyc3.digitaloceanspaces.com", "nyc3.digitaloceanspaces.com")]
    [InlineData("someone.id.au", "someone.id.au")]
    [InlineData("www.someone.id.au", "someone.id.au")]
    [InlineData("api.id.me", "id.me")]
    [InlineData("github.io", "github.io")]
    [InlineData("co.uk", "co.uk")]
    [InlineData("example", "example")]
    public void Names_count_as_one_site_by_a_shared_suffix_and_one_label_or_else_their_last_two_labels(string site, string group) => KnownSites.GroupOf(site).ShouldBe(group);
}

using System.Collections.Frozen;

namespace Saffron.Core.Commands.Registry;

/// <summary>What a site of <see cref="KnownSites.ReceivingSites"/> is made for (feature 0056, AC-20b).</summary>
public enum ReceivingKind
{
    /// <summary>Shows its owner whatever is sent to an address they made up, or every lookup of a name.</summary>
    RequestCatcher,

    /// <summary>Takes a text or a file from anyone, without a login, and gives back an address.</summary>
    PasteOrFileDrop,

    /// <summary>Leads to a program on somebody's own computer.</summary>
    Tunnel,

    /// <summary>Puts what is sent into somebody's chat, phone or automation.</summary>
    ChatWebhook,
}

/// <summary>
/// Feature 0056: Saffron's closed lists of sites. An entry stands for itself and every name under it. Names only, compared in their canonical form
/// (<see cref="RegistryHosts.Canonical"/>): nothing is resolved, and none of it is complete. A new site of the same kind isn't here until it is added.
/// </summary>
public static class KnownSites
{
    /// <summary>
    /// AC-20b: sites made to receive data or pass it on. A command has no download to fetch from one, so naming one is refused while the approving agent answers. A site that is
    /// also where people keep real downloads (GitHub, Dropbox, Google Drive, MEGA, MediaFire) isn't here but in <see cref="SharedHosts"/>, nor is the maker's own site of a
    /// tunnel (<c>ngrok.com</c>), which its program is installed from.
    /// </summary>
    public static IReadOnlyDictionary<string, ReceivingKind> ReceivingSites { get; } = Table(
        (ReceivingKind.RequestCatcher,
        [
            "webhook.site", "requestbin.com", "requestbin.net", "requestcatcher.com", "requestinspector.com", "pipedream.net", "beeceptor.com", "hookbin.com", "putsreq.com",
            "ptsv2.com", "ptsv3.com", "postb.in", "rbaskets.in", "typedwebhook.tools", "webhook.cool", "hkdk.events", "smee.io", "play.svix.com", "webhook-test.com",

            // Security testers' own: they record every request and every name looked up.
            "interact.sh", "interactsh.com", "requestrepo.com", "oast.pro", "oast.live", "oast.site", "oast.online", "oast.fun", "oast.me", "oastify.com", "burpcollaborator.net", "canarytokens.com", "dnslog.cn",
            "ceye.io", "pingb.in", "bxss.me", "xss.ht",
        ]),
        (ReceivingKind.PasteOrFileDrop,
        [
            "pastebin.com", "paste.ee", "paste.rs", "pastes.dev", "hastebin.com", "dpaste.com", "dpaste.org", "ix.io", "sprunge.us", "termbin.com", "clbin.com", "bpa.st",
            "rentry.co", "rentry.org", "ghostbin.com", "privatebin.net", "controlc.com", "justpaste.it", "0x0.st", "transfer.sh", "file.io", "temp.sh", "tmpfiles.org",
            "gofile.io", "catbox.moe", "bashupload.com", "oshi.at", "uguu.se", "pixeldrain.com", "filebin.net", "keep.sh", "ufile.io", "sendspace.com", "wetransfer.com", "we.tl",
            "paste.debian.net",
        ]),
        (ReceivingKind.Tunnel,
        [
            "ngrok.io", "ngrok.app", "ngrok.dev", "ngrok-free.app", "ngrok-free.dev", "trycloudflare.com", "cfargotunnel.com", "loca.lt", "localtunnel.me", "serveo.net",
            "localhost.run", "lhr.life", "lhr.rocks", "pagekite.me", "bore.pub", "tunnelmole.net", "pinggy.link", "share.zrok.io", "devtunnels.ms", "loclx.io",
            "sharedwithexpose.com", "ts.net", "app.github.dev",
        ]),
        (ReceivingKind.ChatWebhook,
        [
            "hooks.slack.com", "webhook.office.com", "chat.googleapis.com", "api.telegram.org", "oapi.dingtalk.com", "qyapi.weixin.qq.com", "open.feishu.cn", "open.larksuite.com",

            // Its webhooks are on the same name as everything else of its.
            "discord.com", "discordapp.com",

            // Automations and notifications that start with a request from anyone who has the address.
            "hooks.zapier.com", "maker.ifttt.com", "hook.integromat.com", "hook.eu1.make.com", "hook.eu2.make.com", "hook.us1.make.com", "hook.us2.make.com", "logic.azure.com",
            "ntfy.sh", "api.pushover.net", "api.pushbullet.com",
        ]));

    /// <summary>One name for everybody's files, told apart only by the path, which Saffron can't see.</summary>
    private static readonly string[] OneNameForAll =
    [
        "github.com", "ghcr.io", "gitlab.com", "bitbucket.org", "codeberg.org", "git.sr.ht", "sourceforge.net", "huggingface.co", "hf.co", "archive.org", "docker.io",
        "gitea.com", "quay.io", "gcr.io", "pkg.dev", "public.ecr.aws", "jsdelivr.net", "unpkg.com", "dropbox.com", "dropboxusercontent.com", "drive.google.com", "docs.google.com", "mega.nz", "mega.co.nz", "mediafire.com",
        "onedrive.live.com", "1drv.ms", "sharepoint.com",
    ];

    /// <summary>A name for each customer, under one of these. Beside <see cref="RegistryHosts.IsSharedHosting"/>'s, which a <c>*.</c> entry of the user's list may not cover.</summary>
    private static readonly string[] OneNameEach =
    [
        "core.windows.net", "azurecontainerapps.io", "digitaloceanspaces.com", "ondigitalocean.app", "backblazeb2.com", "supabase.co", "railway.app", "deno.dev", "surge.sh",
        "glitch.me", "replit.dev", "replit.app", "repl.co", "pythonanywhere.com", "hf.space", "val.run", "codeberg.page", "bitbucket.io",
    ];

    /// <summary>Where a region stands between the shared name and a customer's: <c>*</c> is any one label (<c>bucket.s3.eu-west-1.amazonaws.com</c>).</summary>
    private static readonly string[][] Regional = [["s3", "*", "amazonaws", "com"], ["*", "digitaloceanspaces", "com"]];

    private static readonly FrozenSet<string> Shared = OneNameForAll.Concat(OneNameEach).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Customers = OneNameEach.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>AC-30b: hosts where anyone can put files and receive data, beside <see cref="RegistryHosts.IsSharedHosting"/>'s.</summary>
    public static IReadOnlyCollection<string> SharedHosts { get; } = [.. OneNameForAll, .. OneNameEach];

    /// <summary>What <paramref name="site"/>, canonical, is made for when it is made to receive or pass on data; null for any other.</summary>
    public static ReceivingKind? Receiving(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        foreach (string name in SelfAndParents(site))
        {
            if (ReceivingSites.TryGetValue(name, out ReceivingKind kind))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>AC-30b: whether anyone can put files at <paramref name="site"/>, canonical, and receive data there.</summary>
    public static bool IsShared(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return RegistryHosts.IsSharedHosting(site) || SelfAndParents(site).Any(Shared.Contains);
    }

    /// <summary>
    /// AC-23a: the name that <paramref name="site"/>, canonical, counts under: the longest suffix it ends in that unrelated people have names under (<c>co.uk</c>,
    /// <c>github.io</c>, <c>s3.eu-west-1.amazonaws.com</c>) with the one label before it, or else its last two labels. So a refused site isn't a new one under another first label.
    /// </summary>
    public static string GroupOf(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        string under = site;
        foreach (string name in SelfAndParents(site))
        {
            if (RegistryHosts.IsSuffixItself(name) || Customers.Contains(name) || IsRegional(name))
            {
                return under;
            }

            under = name;
        }

        return string.Join('.', site.Split('.').TakeLast(2));
    }

    private static bool IsRegional(string name)
    {
        string[] labels = name.Split('.');
        return Regional.Any(suffix => suffix.Length == labels.Length && suffix.Zip(labels).All(pair => pair.First == "*" || pair.First == pair.Second));
    }

    /// <summary>The name, then each name it is under: <c>a.b.c</c>, <c>b.c</c>, <c>c</c>.</summary>
    private static IEnumerable<string> SelfAndParents(string site)
    {
        yield return site;
        for (int dot = site.IndexOf('.', StringComparison.Ordinal); dot >= 0; dot = site.IndexOf('.', dot + 1))
        {
            yield return site[(dot + 1)..];
        }
    }

    private static FrozenDictionary<string, ReceivingKind> Table(params (ReceivingKind Kind, string[] Sites)[] kinds) =>
        kinds.SelectMany(kind => kind.Sites.Select(site => KeyValuePair.Create(site, kind.Kind))).ToFrozenDictionary(StringComparer.Ordinal);
}

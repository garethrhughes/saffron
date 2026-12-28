using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0046, AC-5: npm's shortened commands. Both lists are every beginning of every command and alias, sorted by what npm 11.11.0's own
/// resolver (<c>lib/utils/cmd-list.js</c>, <c>deref</c>) made of each on 2026-12-27.
/// </summary>
public sealed class NpmCommandsTests
{
    private const string Publishing = """
        ac acc acce acces access add- add-u add-us add-use add-user addu addus adduse adduser aut auth autho author dep depr depre deprec depreca
        deprecat deprecate dist-tag dist-tags logi login og ogr or org ow own owne owner pro prof profi profil profile pu pub publ publi publis
        publish tea team to tok toke token tr tru trus trust und unde undep undepr undepre undeprec undepreca undeprecat undeprecate unp unpu unpub
        unpubl unpubli unpublis unpublish
        """;

    private const string Others = """
        a ad add au aud audi audit b bu bug bugs c ca cac cach cache ci cit cl cle clea clean clean- clean-i clean-in clean-ins clean-inst clean-insta
        clean-instal clean-install clean-install- clean-install-t clean-install-te clean-install-tes clean-install-test co com comp compl comple
        complet completi completio completion con conf confi config cr cre crea creat create d dd ddp de ded dedu dedup dedupe di dif diff dis dist
        dist- dist-t dist-ta do doc docs doct docto doctor e ed edi edit ex exe exec exp expl expla explai explain explo explor explore f fi fin find
        find- find-d find-du find-dup find-dupe find-dupes fu fun fund g ge get h he hel help help- help-s help-se help-sea help-sear help-searc
        help-search hl hle hlep ho hom home i ic in inf info ini init inn inni innit ins inst insta instal install install- install-c install-ci
        install-ci- install-ci-t install-ci-te install-ci-tes install-ci-test install-cl install-cle install-clea install-clean install-t install-te
        install-tes install-test is isn isnt isnta isntal isntall isntall- isntall-c isntall-cl isntall-cle isntall-clea isntall-clean iss issu issue
        issues it l la li lin link lis list ll ln lo log logo logou logout ls o ou out outd outda outdat outdate outdated p pa pac pack pi pin ping pk
        pkg pr pre pref prefi prefix pru prun prune q qu que quer query r rb re reb rebu rebui rebuil rebuild rem remo remov remove rep repo res rest
        resta restar restart rm ro roo root ru rum run run- run-s run-sc run-scr run-scri run-scrip run-script s sb sbo sbom se sea sear searc search
        set sh sho show shr shri shrin shrink shrinkw shrinkwr shrinkwra shrinkwrap si sit st sta star stars start sto stop t te tes test ts tst u ud
        udp udpa udpat udpate un uni unin unins uninst uninsta uninstal uninstall unl unli unlin unlink uns unst unsta unstar up upd upda updat update
        upg upgr upgra upgrad upgrade ur urn v ve ver veri veris veriso verison vers versi versio version vi vie view w wh who whoa whoam whoami why x
        """;

    [Fact]
    public void Each_beginning_is_read_as_npm_reads_it()
    {
        Words(Publishing).Where(word => !NpmCommands.Publishes(word)).ShouldBeEmpty();
        Words(Others).Where(NpmCommands.Publishes).ShouldBeEmpty();
    }

    /// <summary>npm turns a capital into a dash and a small letter first.</summary>
    [Fact]
    public void Capitals_are_dashes()
    {
        foreach (string word in (string[])["distTag", "distTags", "addUser", "addU"])
        {
            NpmCommands.Publishes(word).ShouldBeTrue(word);
        }

        NpmCommands.Publishes("Publish").ShouldBeFalse();
        NpmCommands.Publishes(string.Empty).ShouldBeFalse();
    }

    private static string[] Words(string text) => text.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
}

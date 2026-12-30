using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Saffron.Storage.Sqlite.Migrations;

/// <summary>One numbered script: <c>NNNN_name.sql</c>.</summary>
public sealed record MigrationScript(int Version, string Name, string Sql)
{
    /// <summary>Recorded in <c>schema_version</c> when the script is applied. Line endings do not change it.</summary>
    public string Sha256 { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));
}

/// <summary>The scripts built into this assembly (feature brief 0001, section 3.4).</summary>
public static class MigrationScripts
{
    private const string Extension = ".sql";
    private const int VersionDigits = 4;

    /// <summary>
    /// The hash of every script that has shipped. An applied script is never edited: a test recomputes each
    /// script's hash against this list, so an edit fails the build's tests rather than a user's database.
    /// </summary>
    public static IReadOnlyDictionary<int, string> ShippedSha256 { get; } = new Dictionary<int, string>
    {
        [1] = "d4ce915140c771e69d160bae0c2554bd13ef02ec50cb3148565ca118c393f463",
        [2] = "6308ea0d90cc314077212ed53a1b4d211e80aacb0c209e8eac7bb20583a7ab36",
        [3] = "ab1be49226fa296184f468b06bb2e73449ac7f5c4f33cad4e78c762ef82c9373",
        [4] = "a35f84ec4438c3963edfade37963ebd6b233425935915aed0f02cba9fc68b393",
        [5] = "13499f4223c0307612cffa81db92e6f8df0f527aee87160e91acd7846b87a6ef",
        [6] = "1e889b330a8ba0dadf0e1a09efa0874a23f6525a7f843e73a07f44702f69268f",
        [7] = "912eca822a9d537fe566e98a3fcec501a167582404fd576f86f4287a6167cb66",
        [8] = "72e29fd1ee3120e79ebbc209bd99353ebdbf49d6a7c6c7947415311af66dfb83",
        [9] = "0df9134d1f787ba3efb27b278dd3aa827297f738b04aa5f9c7a7b3333a94d1dd",
        [10] = "d0795915964299e7452e6538ef6787a19cb0808dced63b08bf19bc81fe454994",
        [11] = "523080a0205f1be8c9329eeaa5435e81a60c3dfb41e82f4a2d5fd97ad155abda",
        [12] = "542c082e4be006e61c7ebf4d6e687d457d796290c4387efdab500303ef545f27",
        [13] = "9cb8332a1ae6e478d6364eaef11be991fa1d1fd9043e7691ba694030c84709b2",
        [14] = "06ffe7547ec43b037fdd4e5bf9d076f5e0345b8b6ed620f13d7df8755fcfa6a8",
        [15] = "f8ab20b47a0ba44065e114e84d6604be8a540108603218e2c95bad5fd620ca4a",
        [16] = "5bafaaf9b5713324f341e8edb337570ad7071c840f39f89c04e07e26ffad25fb",
        [17] = "7d04018a894e4a6a825312edd5eea8af335fae39fa606250575fcd82f6a2f26b",
        [18] = "a94e242fffc7c39605619125e551d728b1a59bacdec7cb41947780d8360597aa",
        [19] = "15616557bf58a8692e630fd56a73065ed16194d1a6d81b86fc9864b33f2e3812",
        [20] = "2178cc1bcc419971646a3c715419d02921183f005b4cb88479b6519ab5a0b977",
        [21] = "852eab351a0ff2e83f8bc461b2d78d4417eff622c0eec551118c5a4d2a87927d",
        [22] = "841e13a1451e3b2ad806c8ee273c7d37f08d82e29ee6ae10e61df58fa98f3492",
        [23] = "2844c47191fffe83136256e9cc2c88062737f2040306adc82411fc649acc206f",
    };

    public static IReadOnlyList<MigrationScript> Embedded { get; } = Load();

    private static List<MigrationScript> Load()
    {
        Assembly assembly = typeof(MigrationScripts).Assembly;
        List<MigrationScript> scripts = [];
        foreach (string resource in assembly.GetManifestResourceNames())
        {
            if (!resource.EndsWith(Extension, StringComparison.Ordinal))
            {
                continue;
            }

            int version = int.Parse(resource.AsSpan(0, VersionDigits), NumberStyles.None, CultureInfo.InvariantCulture);
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using StreamReader reader = new(stream, Encoding.UTF8);
            scripts.Add(new MigrationScript(version, resource[..^Extension.Length], reader.ReadToEnd()));
        }

        scripts.Sort((left, right) => left.Version.CompareTo(right.Version));
        return scripts;
    }
}

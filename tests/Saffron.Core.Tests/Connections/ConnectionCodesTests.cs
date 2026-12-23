using System.Reflection;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

public sealed class ConnectionCodesTests
{
    [Fact]
    public void Every_code_has_a_sentence_of_its_own()
    {
        string[] codes = [.. typeof(ConnectionCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)];

        codes.ShouldContain(ConnectionCodes.AgentsCanChange);
        codes.ShouldAllBe(code => ConnectionCodes.IsKnown(code));
        ConnectionCodes.IsKnown("not a code").ShouldBeFalse();
        codes.Append("not a code").Select(ConnectionCodes.Sentence).ShouldBeUnique();
    }
}

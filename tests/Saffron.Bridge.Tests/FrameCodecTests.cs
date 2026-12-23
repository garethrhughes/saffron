using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>Feature 0003, section 2.4 "Framing": a 4-byte big-endian length, then that many bytes of UTF-8 JSON.</summary>
public sealed class FrameCodecTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_frame_is_a_big_endian_length_then_its_json()
    {
        using MemoryStream stream = new();

        await FrameCodec.WriteAsync(stream, new WelcomeFrame(1), Cancel);

        byte[] written = stream.ToArray();
        string json = Encoding.UTF8.GetString(written.AsSpan(FrameCodec.HeaderBytes));
        BinaryPrimitives.ReadUInt32BigEndian(written).ShouldBe((uint)(written.Length - FrameCodec.HeaderBytes));
        json.ShouldBe("""{"type":"welcome","v":1}""");
    }

    public static TheoryData<Frame> EveryFrame => new()
    {
        new HelloFrame(1, "Y2FwYWJpbGl0eQ"),
        new WelcomeFrame(1),
        new ToolsFrame([new ToolDefinition("notes__find", "Finds", JsonElement.Parse("""{"type":"object","x":[1,null]}"""))]),
        new CallFrame(7, JsonElement.Parse("""{"tool_name":"Bash","input":{"command":"ls"},"tool_use_id":"toolu_1"}"""), "approve"),
        new CancelFrame(7),
        new AnswerFrame(7, Text: """{"behavior":"allow"}""", Error: null),
        new AnswerFrame(8, Text: null, Error: "hub_lost"),
        new CallFrame(9, JsonElement.Parse("""{"command":"ls","timeout":5000}"""), "run", JsonElement.Parse("""{"claudecode/toolUseId":"toolu_9"}""")),
        new AnswerFrame(9, Text: "Exit code 2\nno such file", Error: null, IsError: true),
    };

    /// <summary>Issue #59: what the bridge catches when a call's arguments cannot be written. Nothing reaches the stream.</summary>
    [Fact]
    public async Task A_call_holding_half_a_surrogate_pair_throws_a_json_exception_and_writes_nothing()
    {
        using MemoryStream stream = new();

        await Should.ThrowAsync<JsonException>(() => FrameCodec.WriteAsync(stream, new CallFrame(1, JsonElement.Parse("""{"x":"\ud83d"}"""), "approve"), Cancel).AsTask());

        stream.Length.ShouldBe(0);
    }

    [Fact]
    public async Task A_run_call_names_its_tool_and_carries_its_meta_and_a_failed_answer_says_so()
    {
        using MemoryStream stream = new();
        await FrameCodec.WriteAsync(stream, new CallFrame(9, JsonElement.Parse("""{"command":"ls"}"""), "run", JsonElement.Parse("""{"k":"v"}""")), Cancel);
        await FrameCodec.WriteAsync(stream, new AnswerFrame(9, "x", null, IsError: true), Cancel);
        await FrameCodec.WriteAsync(stream, new AnswerFrame(10, "y", null), Cancel);
        string text = Encoding.UTF8.GetString(stream.ToArray());

        text.ShouldContain("""{"type":"call","id":9,"arguments":{"command":"ls"},"tool":"run","meta":{"k":"v"}}""");
        text.ShouldContain("""{"type":"answer","id":9,"text":"x","is_error":true}""");
        text.ShouldContain("""{"type":"answer","id":10,"text":"y"}""");
        FrameCodec.Version.ShouldBe(3);
    }

    [Theory]
    [MemberData(nameof(EveryFrame))]
    public async Task Every_frame_reads_back_as_it_was_written(Frame frame)
    {
        using MemoryStream stream = new();
        await FrameCodec.WriteAsync(stream, frame, Cancel);
        stream.Position = 0;

        Frame? read = await FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, Cancel);

        JsonOf(read!).ShouldBe(JsonOf(frame));
        read!.GetType().ShouldBe(frame.GetType());
    }

    [Fact]
    public async Task The_end_of_the_stream_before_a_header_is_no_frame()
    {
        using MemoryStream stream = new();

        (await FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, Cancel)).ShouldBeNull();
    }

    [Fact]
    public async Task A_frame_longer_than_the_limit_is_refused_before_its_body_is_read()
    {
        using MemoryStream stream = new(Header(1025));

        BridgeProtocolException refused = await Should.ThrowAsync<BridgeProtocolException>(() => FrameCodec.ReadAsync(stream, 1024, Cancel).AsTask());

        refused.Code.ShouldBe(BridgeProtocolException.FrameTooLarge);
    }

    [Fact]
    public async Task A_frame_larger_than_sixteen_mebibytes_is_never_written()
    {
        using MemoryStream stream = new();
        AnswerFrame huge = new(1, new string('x', FrameCodec.MaxFrameBytes), Error: null);

        BridgeProtocolException refused = await Should.ThrowAsync<BridgeProtocolException>(() => FrameCodec.WriteAsync(stream, huge, Cancel).AsTask());

        refused.Code.ShouldBe(BridgeProtocolException.FrameTooLarge);
        stream.Length.ShouldBe(0);
    }

    [Fact]
    public async Task A_stream_that_ends_inside_a_frame_is_a_protocol_error()
    {
        using MemoryStream stream = new([.. Header(10), .. "{\"ty"u8.ToArray()]);

        BridgeProtocolException refused = await Should.ThrowAsync<BridgeProtocolException>(() => FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, Cancel).AsTask());

        refused.Code.ShouldBe(BridgeProtocolException.Protocol);
    }

    [Theory]
    [InlineData("""{"type":"launch","v":1}""")]
    [InlineData("""{"v":1}""")]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task A_frame_that_is_not_one_of_the_six_is_a_protocol_error(string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        using MemoryStream stream = new([.. Header(body.Length), .. body]);

        BridgeProtocolException refused = await Should.ThrowAsync<BridgeProtocolException>(() => FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, Cancel).AsTask());

        refused.Code.ShouldBe(BridgeProtocolException.Protocol);
    }

    [Fact]
    public void A_hello_never_shows_its_capability_when_printed()
    {
        HelloFrame hello = new(1, "c2VjcmV0LWNhcGFiaWxpdHk");

        hello.ToString().ShouldNotContain("c2VjcmV0LWNhcGFiaWxpdHk");
    }

    private static byte[] Header(int length)
    {
        byte[] header = new byte[FrameCodec.HeaderBytes];
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        return header;
    }

    private static string JsonOf(Frame frame) => JsonSerializer.Serialize(frame, FrameJsonContext.Default.Frame);
}

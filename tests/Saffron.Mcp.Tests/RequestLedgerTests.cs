using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>ADR 0083: one approved call is one request and has one answer, whichever kind of server it goes to. Here without the library, which takes messages side by side.</summary>
public sealed class RequestLedgerTests
{
    private readonly RequestLedger _ledger = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_first_answer_counts_be_it_an_error_or_a_result(bool errorFirst)
    {
        using RequestLedger.OneRequest call = _ledger.Expect();
        _ledger.TakeTurn(Call(call.Id));
        JsonRpcMessage first = errorFirst ? Error(call.Id) : Result(call.Id);

        _ledger.Settled(first).ShouldBeSameAs(first);
        _ledger.Settled(errorFirst ? Result(call.Id) : Error(call.Id)).ShouldBeNull();
        _ledger.Settled(errorFirst ? Error(call.Id) : Result(call.Id)).ShouldBeNull();
    }

    /// <summary>The numbers can be guessed, so a server can answer before it was asked.</summary>
    [Fact]
    public void An_answer_that_comes_before_its_request_was_written_is_passed_over_and_the_real_one_counts()
    {
        using RequestLedger.OneRequest call = _ledger.Expect();

        _ledger.Settled(Result(call.Id)).ShouldBeNull();
        _ledger.Settled(Error(call.Id)).ShouldBeNull();
        _ledger.TakeTurn(Call(call.Id));

        JsonRpcMessage real = Result(call.Id);
        _ledger.Settled(real).ShouldBeSameAs(real);
    }

    [Fact]
    public void A_request_has_one_turn_and_one_nobody_asked_for_has_none()
    {
        using RequestLedger.OneRequest call = _ledger.Expect();
        _ledger.TakeTurn(Call(call.Id));

        Should.Throw<NotExpectedException>(() => _ledger.TakeTurn(Call(call.Id)));
        Should.Throw<NotExpectedException>(() => _ledger.TakeTurn(Call(new RequestId(2))));
        call.Dispose();
        Should.Throw<NotExpectedException>(() => _ledger.TakeTurn(Call(call.Id)));
    }

    private static JsonRpcRequest Call(RequestId id) => new() { Id = id, Method = RequestLedger.CallMethod };

    private static JsonRpcResponse Result(RequestId id) => new() { Id = id, Result = new JsonObject { ["content"] = new JsonArray() } };

    private static JsonRpcError Error(RequestId id) => new() { Id = id, Error = new JsonRpcErrorDetail { Code = -32602, Message = "no" } };
}

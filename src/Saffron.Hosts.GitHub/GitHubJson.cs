using System.Text.Json.Serialization;

namespace Saffron.Hosts.GitHub;

// GitHub's JSON shapes, only the fields Saffron reads or sends (feature 0036, AC-4; ADR 0076, point 10). Source-generated (AOT).
// Unknown fields are ignored; a missing required field or a null where none is allowed fails the read, and the caller then checks
// every value (a positive number, a commit id, a known state) before it leaves this project.

/// <summary><c>GET /repos/{owner}/{repo}</c>.</summary>
internal sealed record RepositoryJson([property: JsonPropertyName("default_branch"), JsonRequired] string DefaultBranch);

/// <summary>A pull request's head.</summary>
internal sealed record HeadJson([property: JsonPropertyName("sha"), JsonRequired] string Sha);

/// <summary>
/// A pull request, from a list, a creation or a read. A list's items are GitHub's shorter shape, with no <c>merged</c>; a field only
/// some replies carry is optional here, and each caller requires what it reads.
/// </summary>
internal sealed record PullRequestJson(
    [property: JsonPropertyName("number"), JsonRequired] int Number,
    [property: JsonPropertyName("head"), JsonRequired] HeadJson Head,
    [property: JsonPropertyName("draft")] bool? Draft = null,
    [property: JsonPropertyName("state")] string? State = null,
    [property: JsonPropertyName("merged")] bool? Merged = null);

/// <summary><c>POST /repos/{owner}/{repo}/pulls</c>'s body.</summary>
internal sealed record CreatePullRequestJson(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("head")] string Head,
    [property: JsonPropertyName("base")] string Base,
    [property: JsonPropertyName("draft")] bool Draft);

/// <summary>One check run.</summary>
internal sealed record CheckRunJson(
    [property: JsonPropertyName("name"), JsonRequired] string Name,
    [property: JsonPropertyName("status"), JsonRequired] string Status,
    [property: JsonPropertyName("conclusion")] string? Conclusion = null);

/// <summary><c>GET /repos/{owner}/{repo}/commits/{ref}/check-runs</c>.</summary>
internal sealed record CheckRunsJson(
    [property: JsonPropertyName("total_count"), JsonRequired] int TotalCount,
    [property: JsonPropertyName("check_runs"), JsonRequired] IReadOnlyList<CheckRunJson> CheckRuns);

/// <summary>One commit status.</summary>
internal sealed record CommitStatusJson(
    [property: JsonPropertyName("context"), JsonRequired] string Context,
    [property: JsonPropertyName("state"), JsonRequired] string State);

/// <summary><c>GET /repos/{owner}/{repo}/commits/{ref}/status</c>.</summary>
internal sealed record CombinedStatusJson([property: JsonPropertyName("statuses"), JsonRequired] IReadOnlyList<CommitStatusJson> Statuses);

/// <summary>An error reply: its message and each error's message, read only to tell GitHub's named refusals apart.</summary>
internal sealed record ErrorJson(
    [property: JsonPropertyName("message")] string? Message = null,
    [property: JsonPropertyName("errors")] IReadOnlyList<ErrorItemJson>? Errors = null);

internal sealed record ErrorItemJson([property: JsonPropertyName("message")] string? Message = null);

[JsonSourceGenerationOptions(
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(RepositoryJson))]
[JsonSerializable(typeof(PullRequestJson))]
[JsonSerializable(typeof(IReadOnlyList<PullRequestJson>))]
[JsonSerializable(typeof(CreatePullRequestJson))]
[JsonSerializable(typeof(CheckRunsJson))]
[JsonSerializable(typeof(CombinedStatusJson))]
[JsonSerializable(typeof(ErrorJson))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;

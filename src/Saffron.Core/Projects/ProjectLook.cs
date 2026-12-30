namespace Saffron.Core.Projects;

/// <summary>
/// What a check finds when it looks for the projects again in the thread's own folder (feature 0051, AC-20): it only says what isn't covered, and nothing is run for it.
/// The folders are the repository's: never logged.
/// </summary>
public sealed record ProjectLook(PartsLookState State)
{
    /// <summary>The parts there are now; only the top folder's when <see cref="State"/> is not <see cref="PartsLookState.Whole"/>.</summary>
    public IReadOnlyList<ProjectPart> Parts { get; init; } = [];

    /// <summary>The folders a part above builds and tests with its own detected check.</summary>
    public IReadOnlyList<PartMember> Known { get; init; } = [];

    /// <summary>The folders a part above may test; Saffron can't tell.</summary>
    public IReadOnlyList<PartMember> NotKnown { get; init; } = [];

    public int MoreNotKnown { get; init; }

    /// <summary>The parts of more than one kind whose detected check leaves some kind's tests out.</summary>
    public IReadOnlyList<UntestedKinds> Untested { get; init; } = [];

    /// <summary>Its counts only.</summary>
    public override string ToString() => $"{nameof(ProjectLook)} {{ {State}, {Parts.Count}, {Known.Count}, {NotKnown.Count + MoreNotKnown}, {Untested.Count} }}";
}

/// <param name="Kinds">The kinds whose tests <paramref name="Check"/> leaves out, joined as a part's are.</param>
/// <param name="Check">The detected line they are left out of; of any other line nothing is known.</param>
public sealed record UntestedKinds(string Folder, string Kinds, string Check)
{
    public override string ToString() => $"{nameof(UntestedKinds)} {{ {Kinds} }}";
}

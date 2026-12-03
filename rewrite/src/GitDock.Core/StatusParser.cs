namespace GitDock.Core;

/// <summary>One line of <c>git status --porcelain=v1 -z</c>.</summary>
/// <param name="Index">Status letter of the staged side (space = unchanged).</param>
/// <param name="WorkTree">Status letter of the working-folder side (space = unchanged).</param>
/// <param name="Path">The path, exactly as git prints it with -z (never quoted or escaped).</param>
/// <param name="OriginalPath">For renames and copies: where the file came from.</param>
public sealed record StatusEntry(char Index, char WorkTree, string Path, string? OriginalPath = null)
{
    /// <summary>A file git does not track yet.</summary>
    public bool IsUntracked => Index == '?' && WorkTree == '?';

    /// <summary>A file git was told to ignore (only listed when asked for).</summary>
    public bool IsIgnored => Index == '!' && WorkTree == '!';

    /// <summary>A merge that stopped on this file and needs a person to decide.</summary>
    public bool IsConflicted =>
        Index == 'U' || WorkTree == 'U' ||
        (Index == 'A' && WorkTree == 'A') ||
        (Index == 'D' && WorkTree == 'D');

    /// <summary>Changes that are already staged (will go into the next commit).</summary>
    public bool IsStaged => !IsUntracked && !IsIgnored && !IsConflicted && Index != ' ';

    /// <summary>Changes in the working folder that are not staged yet.</summary>
    public bool IsUnstaged => !IsIgnored && !IsConflicted && (IsUntracked || WorkTree != ' ');
}

/// <summary>
/// Reads the output of <c>git status --porcelain=v1 -z</c>. The -z form is used on purpose: paths with
/// spaces, accents or quotes arrive as they are, and a rename is two clean fields instead of
/// "old -> new". Pure text in, list out; no git calls here.
/// </summary>
public static class StatusParser
{
    public static IReadOnlyList<StatusEntry> Parse(string? porcelainZ)
    {
        var result = new List<StatusEntry>();
        if (string.IsNullOrEmpty(porcelainZ)) return result;

        var fields = porcelainZ.Split('\0');
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            if (field.Length < 4 || field[2] != ' ') continue; // "XY path": skip the empty tail and anything odd

            var index = field[0];
            var workTree = field[1];
            var path = field[3..];

            // Renames and copies carry the old path in the NEXT field.
            string? original = null;
            if (index is 'R' or 'C' || workTree is 'R' or 'C')
            {
                if (i + 1 < fields.Length)
                {
                    original = fields[i + 1];
                    i++;
                }
            }

            result.Add(new StatusEntry(index, workTree, path, original));
        }
        return result;
    }
}

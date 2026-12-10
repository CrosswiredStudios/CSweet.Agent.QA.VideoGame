using System.Text.RegularExpressions;

namespace CSweet.Agent.QA.VideoGame;

internal static partial class GameQaImageFixture
{
    internal const string Guidance = "The retained QA test created an image that had no local response. " +
        "If that image was a negative control, call repair_missing_test_image. " +
        "The runner can supply it locally and repeat the original measurements once. Do not approve from the failed run.";

    // Deliberately limited to an unambiguous, literal assignment in the authored test.
    // Never install a route at the failed URL. If the game also fetches it, that error
    // must still appear on the fresh run.
    [GeneratedRegex("""\b(?:const|let)\s+(?<image>[A-Za-z_$][A-Za-z0-9_$]*)\s*=\s*document\.createElement\(\s*['"]img['"]\s*\)\s*;\s*\k<image>\.src\s*=\s*(?<q>['"])(?<path>/[A-Za-z0-9_-]{1,80}\.png)\k<q>""", RegexOptions.CultureInvariant)]
    private static partial Regex ImageAssignment();

    internal static Group? MissingImage(GameQaInteractionTesting.State? state)
    {
        if (state is not { Complete: true, Repair: null, ImageFixturePath: null, ImageRepairSpent: false,
                Report: { Passed: false, ScriptError: null } r } || r.Errors.Count is < 1 or > 2 ||
            r.Checks.Count == 0 || !r.Checks.All(c => c.Satisfied && c.Kind is null or "assertion") ||
            !r.Checks.Any(c => c.Criterion >= 0)) return null;
        var matches = ImageAssignment().Matches(state.Script);
        if (matches.Count != 1) return null;
        var path = matches[0].Groups["path"];
        const string prefix = "HTTP 404: ";
        var http = r.Errors.Where(e => e.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (http.Length != 1 || !Uri.TryCreate(http[0][prefix.Length..], UriKind.Absolute, out var uri) ||
            uri.Scheme != "http" || uri.Host != "127.0.0.1" || uri.PathAndQuery != path.Value || uri.Fragment.Length != 0 ||
            !r.Checks.Any(c => c.Evidence.Contains(uri.AbsoluteUri, StringComparison.Ordinal)) ||
            r.Errors.Any(e => e != http[0] && e != "Failed to load resource: the server responded with a status of 404 (Not Found)"))
            return null;
        return path;
    }
}

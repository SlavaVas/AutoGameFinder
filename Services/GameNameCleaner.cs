using System.Text.RegularExpressions;

namespace AutoGameFinder.Services
{
    public static class GameNameCleaner
    {
        private static readonly Regex BracketedTagRegex = new Regex(
            @"\s*[\[\(\{][^\]\)\}]*[\]\)\}]\s*",
            RegexOptions.Compiled);

        private static readonly Regex VersionTagRegex = new Regex(
            @"(?i)(?:^|[\s._-])(?:v(?:er(?:sion)?)?\.?\s*\d+(?:\.\d+)*[a-z]?|build[\s._-]*\d+|rev(?:ision)?[\s._-]*\d+|r\d{3,}|update[\s._-]*\d+|hotfix[\s._-]*\d+|patch[\s._-]*\d+)(?=$|[\s._-])",
            RegexOptions.Compiled);

        private static readonly Regex ReleaseGroupRegex = new Regex(
            @"(?i)(?:^|[\s._-])(?:repack(?:\s+by\s+\w+)?|fitgirl|dodi|elamigos|codex|rune|tenoke|empress|skidrow|plaza|razor1911|flt|hoodlum|cpy|steampunks|goldberg|gog(?:\s*rip)?|portable|multi\d+|eng|rus|x64|x86|win64|win32|pc|rip|full|cracked|goty\s*edition\s*repack)(?=$|[\s._-])",
            RegexOptions.Compiled);

        private static readonly Regex YearSuffixRegex = new Regex(
            @"(?:^|[\s._-])(19\d{2}|20[0-3]\d)$",
            RegexOptions.Compiled);

        private static readonly Regex SeparatorRegex = new Regex(
            @"[_]+",
            RegexOptions.Compiled);

        private static readonly Regex DotSeparatorRegex = new Regex(
            @"(?<=[A-Za-zА-Яа-я0-9]{2})\.(?=[A-Za-zА-Яа-я0-9]{2})",
            RegexOptions.Compiled);

        private static readonly Regex MultiSpaceRegex = new Regex(
            @"\s{2,}",
            RegexOptions.Compiled);

        public static string Clean(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return string.Empty;
            }

            var original = rawName.Trim();
            var cleaned = original;

            // Remove [FitGirl Repack], (2024), (GOG), etc.
            cleaned = BracketedTagRegex.Replace(cleaned, " ");

            // Remove version/build tags before replacing dots so v2.12 stays intact
            cleaned = VersionTagRegex.Replace(cleaned, " ");

            // Replace underscores and word-separating dots with spaces
            cleaned = SeparatorRegex.Replace(cleaned, " ");
            cleaned = DotSeparatorRegex.Replace(cleaned, " ");

            // Remove release group markers
            cleaned = ReleaseGroupRegex.Replace(cleaned, " ");

            // Trim trailing separators and realistic release year suffix if trailing
            cleaned = cleaned.Trim(' ', '-', '_', '.', '+', '~');
            cleaned = YearSuffixRegex.Replace(cleaned, string.Empty);
            cleaned = cleaned.Trim(' ', '-', '_', '.', '+', '~');
            cleaned = MultiSpaceRegex.Replace(cleaned, " ");

            return string.IsNullOrWhiteSpace(cleaned) ? original : cleaned;
        }
    }
}

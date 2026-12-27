using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using HostsPal.Models;

namespace HostsPal.Services;

/// <summary>Parser for hosts files and remote blocklists.</summary>
public static partial class HostsParser
{
    // Markers of the HostsPal block; everything outside belongs to other programs.
    public const string MarkerBegin = "# ==== HostsPal :: Begin ====";
    public const string MarkerOwn = "# ==== HostsPal :: Own entries ====";
    public const string MarkerRemote = "# ==== HostsPal :: Remote blocklists";
    public const string MarkerEnd = "# ==== HostsPal :: End ====";
    public const string GroupPrefix = "# ---- Group: ";
    public const string GroupSuffix = " ----";

    public enum Marker { None, Begin, Own, Remote, End }

    // Also reads the German markers of earlier versions ("Gruppe:").
    [GeneratedRegex(@"^#\s*----\s*(?:Group|Gruppe):\s*(.+?)\s*----\s*$")]
    private static partial Regex GroupHeaderRegex();

    // Markers of earlier versions
    [GeneratedRegex(@"^#\s*====\s*(?:HostsPal|Horst)\s*::\s*(Begin|Anfang|Own entries|Eigene Einträge|Remote blocklists|Remote-Blocklisten|End|Ende)\b")]
    private static partial Regex MarkerRegex();

    // Sections of other programs, e.g. "# Added by Docker Desktop" … "# End of section"
    [GeneratedRegex(@"^#\s*Added by\s+\S", RegexOptions.IgnoreCase)]
    private static partial Regex ForeignStartRegex();

    [GeneratedRegex(@"^#\s*End of section", RegexOptions.IgnoreCase)]
    private static partial Regex ForeignEndRegex();

    public static Marker Classify(string line)
    {
        var m = MarkerRegex().Match(line.Trim());
        if (!m.Success) return Marker.None;
        return m.Groups[1].Value switch
        {
            "Begin" or "Anfang" => Marker.Begin,
            "Own entries" or "Eigene Einträge" => Marker.Own,
            "Remote blocklists" or "Remote-Blocklisten" => Marker.Remote,
            _ => Marker.End
        };
    }

    /// <summary>
    /// Splits a hosts file into the foreign lines before and after the HostsPal block. Without a block,
    /// only marked sections of other programs are kept; all other entries are offered for import.
    /// </summary>
    public static (List<string> Before, List<string> After) SplitForeign(IReadOnlyList<string> lines)
    {
        int begin = -1, own = -1, end = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            switch (Classify(lines[i]))
            {
                case Marker.Begin when begin < 0: begin = i; break;
                case Marker.Own when own < 0: own = i; break;
                case Marker.End: end = i; break;
            }
        }

        if (end >= 0 && (begin >= 0 || own >= 0))
        {
            // Files of earlier versions consist of the block only
            var before = begin >= 0 ? lines.Take(begin).ToList() : new List<string>();
            var after = lines.Skip(end + 1).ToList();
            return (Trim(before), Trim(after));
        }

        var foreign = new List<string>();
        bool inBlock = false;
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (!inBlock && ForeignStartRegex().IsMatch(t))
            {
                if (foreign.Count > 0) foreign.Add("");
                inBlock = true;
            }
            if (inBlock)
            {
                foreign.Add(line.TrimEnd());
                if (ForeignEndRegex().IsMatch(t)) inBlock = false;
            }
        }
        return (new List<string>(), Trim(foreign));

        static List<string> Trim(List<string> l)
        {
            while (l.Count > 0 && string.IsNullOrWhiteSpace(l[0])) l.RemoveAt(0);
            while (l.Count > 0 && string.IsNullOrWhiteSpace(l[^1])) l.RemoveAt(l.Count - 1);
            return l;
        }
    }

    /// <summary>Active names in foreign lines, so remote lists do not add them again.</summary>
    public static IEnumerable<string> ActiveHosts(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0 || t[0] == '#') continue;
            int hash = t.IndexOf('#');
            if (hash >= 0) t = t[..hash];
            var parts = t.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !IsValidIp(parts[0])) continue;
            for (int i = 1; i < parts.Length; i++) yield return parts[i];
        }
    }

    private static readonly char[] Whitespace = { ' ', '\t' };

    /// <summary>Names never taken from remote lists.</summary>
    private static readonly HashSet<string> IgnoredHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost", "localhost.localdomain", "local", "broadcasthost", "localhost4", "localhost6",
        "ip6-localhost", "ip6-loopback", "ip6-localnet", "ip6-mcastprefix",
        "ip6-allnodes", "ip6-allrouters", "ip6-allhosts", "0.0.0.0"
    };

    /// <summary>Sample lines of the Windows default file, not imported.</summary>
    private static readonly HashSet<string> WindowsSampleHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "rhino.acme.com", "x.acme.com", "localhost"
    };

    public static bool IsValidIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        ip = ip.Trim();
        if (!IPAddress.TryParse(ip, out var addr)) return false;
        return addr.AddressFamily == AddressFamily.InterNetworkV6
            ? ip.Contains(':')
            : ip.Count(c => c == '.') == 3;
    }

    public static bool IsValidHostname(string? host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > 253) return false;
        if (host[0] == '.' || host[^1] == '.' || host[0] == '-') return false;

        int labelLength = 0;
        bool onlyDigitsAndDots = true;
        foreach (char c in host)
        {
            if (c == '.')
            {
                if (labelLength == 0) return false;
                labelLength = 0;
                continue;
            }
            bool ok = c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_';
            if (!ok) return false;
            if (c is < '0' or > '9') onlyDigitsAndDots = false;
            if (++labelLength > 63) return false;
        }
        return !onlyDigitsAndDots;
    }

    /// <summary>
    /// Adds the valid names of a remote list (hosts format, domain list, "*.domain", "||domain^") to
    /// <paramref name="into"/> and returns the number of wildcard entries. Adblock rules for a part of
    /// a site are skipped, because a hosts file only knows whole names.
    /// </summary>
    public static int ParseBlocklist(TextReader reader, HashSet<string> into)
    {
        int wildcards = 0;
        string? raw;
        while ((raw = reader.ReadLine()) != null)
        {
            var line = raw.AsSpan().Trim();
            if (line.IsEmpty) continue;

            char first = line[0];
            if (first is '#' or '!' or '[' or ';') continue;   // Kommentare / Adblock-Header
            if (line.StartsWith("@@")) continue;                 // Adblock-Ausnahmen

            int hash = line.IndexOf('#');
            if (hash > 0 && !char.IsWhiteSpace(line[hash - 1]) && ElementRule().IsMatch(line[hash..])) continue;
            if (hash >= 0) line = line[..hash].TrimEnd();
            if (line.IsEmpty) continue;

            if (line.StartsWith("||"))
            {
                line = line[2..];
                int end = line.IndexOfAny('^', '$', '/');
                if (end >= 0)
                {
                    if (!MeansWholeDomain(line[end..])) continue;
                    line = line[..end];
                }
                wildcards++;
                AddHost(line, into);
                continue;
            }

            int ws = line.IndexOfAny(' ', '\t');
            if (ws < 0)
            {
                if (line.StartsWith("*.")) wildcards++;
                AddHost(line, into, needsDot: !line.StartsWith("*."));    // plain domain list
                continue;
            }

            // hosts format: address first, then names
            var first_token = line[..ws];
            if (!LooksLikeIp(first_token)) continue;

            foreach (var token in line[ws..].ToString().Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
                AddHost(token, into, needsDot: true);
        }
        return wildcards;
    }

    /// <summary>Element rules: "example.com##.banner", "example.com#@#.ad" …</summary>
    [GeneratedRegex(@"^#[@?$%]{0,3}#")]
    private static partial Regex ElementRule();

    /// <summary>Options with which "||domain^" still means the whole domain.</summary>
    private static readonly HashSet<string> WholeDomainOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "important", "all", "third-party", "3p", "document", "doc", "popup"
    };

    /// <summary><paramref name="rest"/>: what follows the domain, e.g. "^", "^$third-party", "/banner.js".</summary>
    private static bool MeansWholeDomain(ReadOnlySpan<char> rest)
    {
        if (rest.StartsWith("^")) rest = rest[1..];
        if (rest.StartsWith("|")) rest = rest[1..];
        if (rest.IsEmpty) return true;
        return rest[0] == '$' && rest[1..].ToString().Split(',').All(o => WholeDomainOptions.Contains(o.Trim()));
    }

    private static bool LooksLikeIp(ReadOnlySpan<char> token) =>
        token.Contains(':') || IPAddress.TryParse(token, out _);

    /// <param name="needsDot">Skip single words, e.g. of a login page delivered instead of the list.</param>
    private static void AddHost(ReadOnlySpan<char> token, HashSet<string> into, bool needsDot = false)
    {
        token = token.Trim();
        if (token.StartsWith("*.")) token = token[2..];
        else if (token.StartsWith(".")) token = token[1..];
        if (token.EndsWith(".")) token = token[..^1];
        if (token.IsEmpty) return;

        var host = token.ToString().ToLowerInvariant();
        if (IgnoredHosts.Contains(host)) return;
        if (needsDot && !host.Contains('.')) return;
        if (IsValidHostname(host)) into.Add(host);
    }

    /// <summary>
    /// Reads own entries from a hosts file; with HostsPal markers only the own section.
    /// Commented-out entries become disabled entries.
    /// </summary>
    public static List<HostEntry> ParseOwnEntries(IReadOnlyList<string> lines)
    {
        var result = new List<HostEntry>();
        bool hasMarkers = lines.Any(l => Classify(l) == Marker.Own);
        bool inOwn = !hasMarkers;
        bool inForeign = false;
        string group = "";

        foreach (var rawLine in lines)
        {
            var t = rawLine.Trim();
            if (hasMarkers)
            {
                switch (Classify(t))
                {
                    case Marker.Own: inOwn = true; continue;
                    case Marker.Remote:
                    case Marker.End: inOwn = false; continue;
                }
            }
            else
            {
                // skip sections of other programs
                if (!inForeign && ForeignStartRegex().IsMatch(t)) { inForeign = true; continue; }
                if (inForeign) { if (ForeignEndRegex().IsMatch(t)) inForeign = false; continue; }
            }
            if (!inOwn || t.Length == 0) continue;

            var gm = GroupHeaderRegex().Match(t);
            if (gm.Success) { group = gm.Groups[1].Value; continue; }

            bool disabled = false;
            if (t[0] == '#')
            {
                disabled = true;
                t = t.TrimStart('#').Trim();
            }

            string comment = "";
            int hash = t.IndexOf('#');
            if (hash >= 0)
            {
                comment = t[(hash + 1)..].Trim();
                t = t[..hash].Trim();
            }

            var parts = t.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !IsValidIp(parts[0])) continue;

            for (int i = 1; i < parts.Length; i++)
            {
                var host = parts[i];
                if (!IsValidHostname(host)) continue;
                if (disabled && WindowsSampleHosts.Contains(host)) continue;
                result.Add(new HostEntry
                {
                    Enabled = !disabled,
                    Ip = parts[0],
                    Host = host,
                    Comment = comment,
                    Group = group
                });
            }
        }
        return result;
    }

    /// <summary>Normalizes whitelist lines.</summary>
    public static IEnumerable<string> NormalizeWhitelist(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            int hash = t.IndexOf('#');
            if (hash >= 0) t = t[..hash].Trim();
            if (t.StartsWith("||")) t = t[2..].TrimEnd('^');
            if (t.Length == 0) continue;
            yield return t.ToLowerInvariant();
        }
    }
}

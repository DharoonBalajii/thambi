using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Speech;

/// <summary>
/// Port of SpeechAcronymSpeller.swift: makes the voice say abbreviations letter by letter.
/// Neural voices read "ESP" like a word; written "E S P" they say the letters. Any run of two or
/// more capitals is spelled out, except ordinary words that are sometimes shouted (AND, OR, OK).
/// A short list of technical abbreviations is spelled even when written in lowercase.
/// Only the text sent to the voice changes; captions keep the sentence as written.
/// </summary>
public static class AcronymSpeller
{
    private static readonly HashSet<string> CapitalisedWordsSaidNormally =
    [
        "OK", "AND", "OR", "NOT", "NAND", "NOR", "THE", "BUT", "YES", "NO", "SO", "DO", "IF", "TO", "ON",
        "IN", "BE", "BY", "GO", "HE", "ME", "MY", "OF", "UP", "WE", "AN", "ALL", "ANY", "ARE", "CAN", "FOR",
        "HOW", "ITS", "MAY", "NEW", "NOW", "ONE", "OUR", "OUT", "WHO", "WHY", "YOU", "ONLY", "JUST", "VERY",
        "ALWAYS", "NEVER", "MUST", "WILL", "THIS", "THAT", "WITH", "ALSO", "ONCE", "EVEN", "SUCH", "EACH",
        "BOTH", "HERE", "THEN", "WHEN",
    ];

    private static readonly string[] LowercaseAbbreviationsAlwaysSpelledOut = new[]
    {
        "tcp", "udp", "ip", "ipv4", "ipv6", "icmp", "arp", "dns", "dhcp", "vpn", "smtp", "imap", "pop3",
        "mta", "mua", "mda", "rfc", "esp", "ike", "http", "https", "ftp", "sftp", "ssh", "ssl", "tls", "api",
        "sdk", "cli", "gui", "url", "uri", "html", "css", "json", "xml", "sql", "cpu", "gpu", "tpu",
        "usb", "ssd", "hdd", "dma", "pcie", "jwt", "csrf", "xss", "cors", "grpc",
        "aes", "rsa", "sha", "md5", "pki", "ocr", "llm", "ide", "os", "ui", "ux", "ai", "ml", "rtt", "mss",
        "cwnd", "aimd", "bgp", "ospf", "mpls", "vlan", "lte", "cdn", "tcp/ip",
    }.OrderByDescending(word => word.Length).ToArray();

    private static readonly Regex LowercaseAbbreviationPattern = new(
        "(?<![A-Za-z0-9'/])(" + string.Join("|", LowercaseAbbreviationsAlwaysSpelledOut.Select(Regex.Escape)) + ")(s?)(?![A-Za-z0-9'/])",
        RegexOptions.CultureInvariant);

    // Group 1: the capitals. Group 2: an optional plural "s" ("ACKs"). Not preceded by a letter
    // ("iOS" is left alone); not followed by a lowercase letter, except a version tag like "IPv6".
    private static readonly Regex AbbreviationPattern = new(
        "(?<![A-Za-z])([A-Z]{2,})(s?)(?:(?![a-z])|(?=v[0-9]))", RegexOptions.CultureInvariant);

    /// <summary>"the ESP header and IKE" -> "the E S P header and I K E".</summary>
    public static string SpelledOut(string text) =>
        SpelledOutCapitalisedAbbreviations(SpelledOutLowercaseTechnicalAbbreviations(text));

    private static string SpelledOutLowercaseTechnicalAbbreviations(string text) =>
        LowercaseAbbreviationPattern.Replace(text, match =>
        {
            // "tcp/ip" is two abbreviations joined by a slash: spell each part.
            var spelledParts = match.Groups[1].Value.Split('/').Select(part =>
            {
                var spelled = new StringBuilder();
                foreach (var character in part.ToUpperInvariant())
                {
                    if (char.IsLetter(character) && spelled.Length > 0 && char.IsLetter(spelled[^1])) spelled.Append(' ');
                    spelled.Append(character);
                }
                return spelled.ToString();
            });
            return string.Join(" ", spelledParts) + match.Groups[2].Value;
        });

    private static string SpelledOutCapitalisedAbbreviations(string text) =>
        AbbreviationPattern.Replace(text, match =>
        {
            var letters = match.Groups[1].Value;
            if (CapitalisedWordsSaidNormally.Contains(letters)) return match.Value;
            var spoken = string.Join(" ", letters.Select(letter => letter.ToString())) + match.Groups[2].Value;
            // "IPv6": keep the lowercase "v" as its own spoken piece ("I P v6", not "I Pv6").
            var afterIndex = match.Index + match.Length;
            if (afterIndex < text.Length && char.IsLower(text[afterIndex])) spoken += " ";
            return spoken;
        });
}

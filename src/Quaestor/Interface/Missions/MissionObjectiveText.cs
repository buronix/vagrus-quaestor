using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace VagrusQuaestor;

/**
    <summary>Extracts explicitly named destinations from visible Journal objectives.</summary>
*/
internal sealed class MissionObjectiveText
{
    private static readonly Regex Break = new(@"<br\s*/?>", RegexOptions.IgnoreCase);
    private static readonly Regex Markup = new(@"<[^>]+>");
    private static readonly Regex Whitespace = new(@"\s+");
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Travel = @"return to|travel to|go to|head to|report to|visit|reach|(?:vuelve|regresa|viaja|ve|dirígete|llega) (?:a|al)|visita";
    private const string Action = @"consult(?: with)?|look for|search for|seek out|find|talk to|speak (?:with|to)|meet(?: with)?|convince|ask|recruit|hire|enlist|acquire|obtain|get|deliver|bring|take|escort|perform|carry out|complete|buy|contact|attend|pick up|warn|investigate|explore|consulta(?: con)?|busca|encuentra|habla con|reúnete con|convence|pregunta a|consigue|recluta|contrata|adquiere|obtén|entrega|lleva|escolta|realiza|efectúa|completa|compra|contacta con|acude a|recoge|avisa|advierte|investiga|explora";
    private static readonly Regex Instruction = new(
        @"(?:^|[.!?;\n]\s*|(?:,\s*|\s+)(?:and(?: then)?|then|y(?: luego)?|luego)\s+)" +
        @"(?:(?:you must|you should|you need to|debes|then|luego)\s+)?" +
        @"(?<verb>" + Travel + "|" + Action + @")(?=\s)", IgnoreCase);
    private static readonly Regex InquiryContinuation = new(@"^\s*,?\s*and(?: then)?\s+find\s*$", IgnoreCase);
    private static readonly Regex InquiryBody = new(@"^out\b", IgnoreCase);
    private static readonly Regex PriorityNote = new(
        @"\G\s*/(?<note>(?:This has to be done before|Esto debe hacerse antes de)\s+[^/\r\n]+)/", IgnoreCase);
    private static readonly Regex TravelVerb = new(@"^(?:" + Travel + @")$", IgnoreCase);
    private static readonly Regex PlaceLink = new(@"\b(?<link>in|at|to|among|within|en|a|al|entre|of|de|del)\s+", IgnoreCase);
    private static readonly Regex Nearby = new(
        @"\b(?:(?:north|south|east|west|northeast|northwest|southeast|southwest|outside) of|near|cerca de|(?:norte|sur|este|oeste|noreste|noroeste|sureste|suroeste) de|(?:alrededores|afueras) de)\s*$",
        IgnoreCase);
    private static readonly Regex Article = new(@"^(?:the|la|las|los|el)\s+", RegexOptions.IgnoreCase);
    private static readonly Regex Continuation = new(@"^(?:,\s*(?:(?:and|or|y|o)\s+)?|\s+(?:and|or|y|o)\s+)", RegexOptions.IgnoreCase);
    private readonly (string Name, string Id)[] places;

    internal MissionObjectiveText(IEnumerable<(string Name, string Id)> names)
    {
        places = names.Select(item => (Name: Clean(item.Name), item.Id))
            .Where(item => item.Name.Length > 0)
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.Key, Id: group.Select(item => item.Id).Distinct().Count() == 1
                ? group.First().Id : null))
            .OrderByDescending(item => item.Name.Length).ToArray();
    }

    internal static string Clean(string text) => Whitespace.Replace(PlainText(text), " ").Trim();

    internal readonly record struct InstructionLocation(string Destination, string Detail);

    /**
        <summary>Splits visible objective text into instructions and resolves explicitly named locations without guessing ambiguous names.</summary>
    */
    internal IReadOnlyList<InstructionLocation> Locations(string description)
    {
        var locations = new List<InstructionLocation>();
        string text = PlainText(description);
        var instructions = Instruction.Matches(text);
        int previousDestinations = 0;
        for (int i = 0; i < instructions.Count; i++)
        {
            var verb = instructions[i].Groups["verb"];
            int end = i + 1 < instructions.Count ? instructions[i + 1].Index : text.Length;
            int bodyStart = verb.Index + verb.Length;
            int sentenceEnd = text.IndexOfAny(new[] { '.', '!', '?', ';', '\n' }, bodyStart, end - bodyStart);
            if (sentenceEnd >= 0) end = sentenceEnd + 1;
            string detail = Clean(text[verb.Index..end]).TrimEnd(',');
            if (detail.Length == 0) continue;

            var known = new List<string>();
            string body = Clean(text[bodyStart..end]);
            if (TravelVerb.IsMatch(verb.Value)) ReadPlaces(body, known);
            if (known.Count == 0)
            {
                foreach (Match link in PlaceLink.Matches(body))
                {
                    if (Nearby.IsMatch(body[..link.Index] + link.Value)) continue;
                    string connector = link.Groups["link"].Value.ToLowerInvariant();
                    if (connector is "of" or "de" or "del" && !PlaceLink.IsMatch(body[..link.Index])) continue;
                    ReadPlaces(body[(link.Index + link.Length)..], known);
                    if (known.Count > 0) break;
                }
            }
            if (known.Count == 0)
            {
                if (previousDestinations > 0 && InquiryContinuation.IsMatch(instructions[i].Value) && InquiryBody.IsMatch(body))
                {
                    // A locationless follow-up about a contact belongs to the preceding encounter.
                    string connector = Clean(text[instructions[i].Index..verb.Index]);
                    string followUp = WithPriority(connector + " " + detail, end);
                    for (int j = locations.Count - previousDestinations; j < locations.Count; j++)
                    {
                        var previous = locations[j];
                        locations[j] = previous with { Detail = previous.Detail + (connector.StartsWith(",") ? "" : " ") + followUp };
                    }
                    continue;
                }
                locations.Add(new InstructionLocation(null, detail));
            }
            else
            {
                detail = WithPriority(detail, end);
                foreach (string destination in known) locations.Add(new InstructionLocation(destination, detail));
            }
            previousDestinations = known.Count;
        }
        return locations;

        string WithPriority(string detail, int end)
        {
            // The Journal puts explicit prerequisites in a separate slash-delimited note.
            var priority = PriorityNote.Match(text, end);
            return priority.Success ? detail + "\n" + Clean(priority.Groups["note"].Value) : detail;
        }
    }

    internal IReadOnlyList<string> Destinations(string description) => Locations(description)
        .Where(result => result.Destination != null).Select(result => result.Destination).Distinct().ToArray();

    /**
        <summary>Identifies known location names within the instruction while enforcing word boundaries.</summary>
    */
    private void ReadPlaces(string text, List<string> known)
    {
        while (text.Length > 0)
        {
            var match = MatchPlace(text);
            if (match.Id == null) break;
            if (!known.Contains(match.Id)) known.Add(match.Id);
            var next = Continuation.Match(text[match.Name.Length..]);
            if (!next.Success) break;
            text = text[(match.Name.Length + next.Length)..];
        }
    }

    private (string Name, string Id) MatchPlace(string text)
    {
        var article = Article.Match(text);
        foreach (var place in places)
        {
            if (MatchesName(text, place.Name)) return place;
            if (article.Success && MatchesName(text[article.Length..], place.Name))
                return (text[..(article.Length + place.Name.Length)], place.Id);
        }
        return default;
    }

    private static bool MatchesName(string text, string name) =>
        text.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
        (IsNameBoundary(text, name.Length) ||
            (text.Length >= name.Length + 2 && text[name.Length..].StartsWith("'s", StringComparison.OrdinalIgnoreCase) &&
                IsNameBoundary(text, name.Length + 2)));

    private static bool IsNameBoundary(string text, int index) =>
        index == text.Length || char.IsWhiteSpace(text[index]) || ",.;:!?)]".Contains(text[index]);

    private static string PlainText(string text) =>
        WebUtility.HtmlDecode(Markup.Replace(Break.Replace(text ?? "", "\n"), ""))
            .Replace('’', '\'').Replace('‘', '\'').Trim();
}

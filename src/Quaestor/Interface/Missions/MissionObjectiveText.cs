using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace VagrusQuaestor;

/**
    <summary>Extracts explicitly named destinations from visible Journal objectives.</summary>
*/
internal sealed partial class MissionObjectiveText
{
    private static readonly Regex Break = new(@"<br\s*/?>", RegexOptions.IgnoreCase);
    private static readonly Regex Markup = new(@"<[^>]+>");
    private static readonly Regex Whitespace = new(@"\s+");
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Travel = @"return to|travel to|go to|head to|report to|visit|reach|(?:vuelve|regresa|viaja|ve|dirígete|llega) (?:a|al)|visita";
    private const string Acquisition = @"acquire|obtain|get|buy|purchase|procure|pick up";
    private const string Delivery = @"deliver|bring|return";
    private const string Rescue = @"bust|break|free|rescue";
    private const string Action = @"consult(?: with)?|look for|search(?: for)?|seek out|find|talk to|speak (?:with|to)|meet(?: with)?|convince|ask|inquire|enquire|petition|gain access|recruit|hire|enlist|" + Acquisition + "|" + Delivery + "|" + Rescue + @"|take|escort|perform|carry out|complete|contact|attend|warn|investigate|explore|retrieve|report back|conclude|consulta(?: con)?|busca|encuentra|habla con|reúnete con|convence|pregunta a|consigue|recluta|contrata|adquiere|obtén|entrega|lleva|escolta|realiza|efectúa|completa|compra|contacta con|acude a|recoge|avisa|advierte|investiga|explora";
    private static readonly Regex Instruction = new(
        @"(?:^|[.!?;\n]\s*|(?:,\s*|\s+)(?:and(?: then)?|then|y(?: luego)?|luego)\s+)" +
        @"(?:(?:you must|you should|you need to|debes|then|luego)\s+)?" +
        @"(?<delegate>have\s+(?-i:[\p{Lu}][\p{L}'-]*)\s+)?(?<verb>" + Travel + "|" + Action + @")(?=\s)", IgnoreCase);
    private static readonly Regex FollowUpConnector = new(@"^\s*,?\s*(?:and(?: then)?|then|y(?: luego)?|luego)\s+", IgnoreCase);
    private static readonly Regex ReferencedObject = new(@"^(?:(?:to|with|for|at|about|from|on|in)\s+)?(?:it|them|him|her|there)\b", IgnoreCase);
    private static readonly Regex InquiryBody = new(@"^out\b", IgnoreCase);
    private static readonly Regex PriorityNote = new(
        @"\G\s*/(?<note>(?:This has to be done before|Esto debe hacerse antes de)\s+[^/\r\n]+)/", IgnoreCase);
    private static readonly Regex TravelVerb = new(@"^(?:" + Travel + @")$", IgnoreCase);
    private static readonly Regex RescueVerb = new(@"^(?:" + Rescue + @")$", IgnoreCase);
    private static readonly Regex RescueSite = new(@"\b(?:out of|from)\s+", IgnoreCase);
    private static readonly Regex LocalLeadership = new(@"^(?:the\s+)?(?:leaders|elders)\s+of\s+", IgnoreCase);
    private static readonly Regex PlaceLink = new(@"\b(?<link>into|in|at|to|among|within|en|a|al|entre|of|de|del)\s+", IgnoreCase);
    private static readonly Regex NonDestinationLink = new(
        @"\b(?:(?:north|south|east|west|northeast|northwest|southeast|southwest|outside|out) of|near|cerca de|(?:norte|sur|este|oeste|noreste|noroeste|sureste|suroeste) de|(?:alrededores|afueras) de)\s*$",
        IgnoreCase);
    private static readonly Regex Article = new(@"^(?:the|la|las|los|el)\s+", RegexOptions.IgnoreCase);
    private static readonly Regex Continuation = new(
        @"^(?:,\s*(?:(?<join>and|or|y|o)\s+)?|\s+(?<join>and|or|y|o)\s+)(?:(?:into|in|at|to|within|en|a|al)\s+)?", IgnoreCase);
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

    internal readonly record struct InstructionLocation(string Destination, string Detail, bool Alternative = false,
        Handoff? Recipient = null, string RecipientDestination = null);

    /**
        <summary>Splits visible objective text into instructions and resolves explicitly named locations without guessing ambiguous names.</summary>
    */
    internal IReadOnlyList<InstructionLocation> Locations(string description)
    {
        var alternatives = Alternatives.Split(PlainText(description));
        if (alternatives.Length == 1) return ReadInstructions(alternatives[0].Trim());
        var choices = new List<InstructionLocation>();
        foreach (string branch in alternatives)
        {
            var instructions = ReadInstructions(branch.Trim());
            if (instructions.Count == 0 && !string.IsNullOrWhiteSpace(branch))
                choices.Add(new InstructionLocation(null, Clean(branch), Alternative: true));
            foreach (var instruction in instructions)
                choices.Add(instruction with { Alternative = true });
        }
        return choices;
    }

    private IReadOnlyList<InstructionLocation> ReadInstructions(string text)
    {
        var locations = new List<InstructionLocation>();
        var instructions = Instruction.Matches(text);
        int previousDestinations = 0;
        for (int i = 0; i < instructions.Count; i++)
        {
            var verb = instructions[i].Groups["verb"];
            int end = i + 1 < instructions.Count ? instructions[i + 1].Index : text.Length;
            int nextInstruction = end;
            int bodyStart = verb.Index + verb.Length;
            int sentenceEnd = text.IndexOfAny(new[] { '.', '!', '?', ';', '\n' }, bodyStart, end - bodyStart);
            if (sentenceEnd >= 0) end = sentenceEnd + 1;
            var delegated = instructions[i].Groups["delegate"];
            string detail = Clean(text[(delegated.Success ? delegated.Index : verb.Index)..end]).TrimEnd(',');
            if (detail.Length == 0) continue;

            var known = new List<string>();
            string body = Clean(text[bodyStart..end]);
            bool travel = TravelVerb.IsMatch(verb.Value);
            var recipient = ReadHandoff(verb.Value, ref body, out string recipientDestination);
            bool alternative = travel && ReadPlaces(body, known);
            if (RescueVerb.IsMatch(verb.Value) && RescueSite.Match(body) is { Success: true } rescue)
                alternative = ReadPlaces(body[(rescue.Index + rescue.Length)..], known);
            if (known.Count == 0) alternative = ReadLinkedPlaces(body, known);
            if (known.Count == 0 && AcquisitionVerb.IsMatch(verb.Value)) ReadAcquisitionSource(body, known);
            if (known.Count == 0 && travel)
            {
                // A return to a settlement's leaders can name their city through their affiliation.
                // An explicit meeting place in the same instruction takes precedence.
                var leadership = LocalLeadership.Match(body);
                if (leadership.Success) alternative = ReadPlaces(body[leadership.Length..], known);
            }
            if (known.Count == 0 && (travel || ContactVerb.IsMatch(verb.Value)) &&
                ContactLocation.IsMatch(text[end..nextInstruction]))
            {
                var location = ContactLocation.Match(text[end..nextInstruction]);
                alternative = ReadLinkedPlaces(location.Value, known);
                if (known.Count > 0) detail += " " + Clean(location.Value);
            }
            if (known.Count == 0)
            {
                if (previousDestinations > 0 && FollowUpConnector.IsMatch(instructions[i].Value) &&
                    (ReferencedObject.IsMatch(body) || verb.Value.Equals("find", StringComparison.OrdinalIgnoreCase) && InquiryBody.IsMatch(body)))
                {
                    // A coordinated action that explicitly refers to the previous contact or object belongs to that location.
                    string connector = Clean(text[instructions[i].Index..verb.Index]);
                    string followUp = WithPriority(connector + " " + detail, end);
                    for (int j = locations.Count - previousDestinations; j < locations.Count; j++)
                    {
                        var previous = locations[j];
                        locations[j] = previous with { Detail = previous.Detail + (connector.StartsWith(",") ? "" : " ") + followUp };
                    }
                    continue;
                }
                locations.Add(new InstructionLocation(null, WithPriority(detail, end), Recipient: recipient, RecipientDestination: recipientDestination));
            }
            else
            {
                detail = WithPriority(detail, end);
                foreach (string destination in known)
                    locations.Add(new InstructionLocation(destination, detail, alternative, recipient, recipientDestination));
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

    private bool ReadLinkedPlaces(string body, List<string> known)
    {
        bool priorLink = false;
        foreach (Match link in PlaceLink.Matches(body))
        {
            if (!NonDestinationLink.IsMatch(body[..link.Index] + link.Value) &&
                (priorLink || link.Groups["link"].Value.ToLowerInvariant() is not ("of" or "de" or "del")))
            {
                bool alternative = ReadPlaces(body[(link.Index + link.Length)..], known);
                if (known.Count > 0) return alternative;
            }
            priorLink = true;
        }
        return false;
    }

    /**
        <summary>Collects named locations in one list and reports whether it offers an explicit choice.</summary>
    */
    private bool ReadPlaces(string text, List<string> known)
    {
        bool alternative = false;
        bool nextIsAlternative = false;
        while (text.Length > 0)
        {
            var match = MatchPlace(text);
            if (match.Id == null) break;
            if (!known.Contains(match.Id))
            {
                known.Add(match.Id);
                alternative |= nextIsAlternative;
            }
            var next = Continuation.Match(text[match.Name.Length..]);
            if (!next.Success) break;
            nextIsAlternative = next.Groups["join"].Value.ToLowerInvariant() is "or" or "o";
            text = text[(match.Name.Length + next.Length)..];
        }
        return alternative;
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VagrusQuaestor;

internal sealed partial class MissionObjectiveText
{
    private static readonly Regex Alternatives = new(@"^[ \t]*(?:or|o)[ \t]*$|\s+(?:or|o)\s+(?=(?:" + Travel + "|" + Action + @")\s)",
        IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex ContactVerb = new(@"^(?:talk to|speak (?:with|to)|meet(?: with)?|report back)$", IgnoreCase);
    private static readonly Regex ContactLocation = new(@"^\s*you can find (?:him|her|them)\s+(?:in|at|within)\s+[^.!?;\n]+[.!?]?", IgnoreCase);
    private static readonly Regex AcquisitionVerb = new(@"^(?:" + Acquisition + @")$", IgnoreCase);
    private static readonly Regex DeliveryVerb = new(@"^(?:" + Delivery + @")$", IgnoreCase);
    private const string Person = @"(?<person>(?-i:[\p{Lu}][\p{L}'-]*))";
    private static readonly Regex AcquireFor = new(@"\b(?<item>[\p{L}'-]+)\s+for\s+" + Person + @"(?=\s+(?:in|at|within)\b)", IgnoreCase);
    private static readonly Regex DeliverTo = new(@"\b(?<item>[\p{L}'-]+)\s+to\s+" + Person + @"(?=\s+(?:to|in|at|within)\b|[.!?;]|$)", IgnoreCase);
    private static readonly Regex DeliveryTarget = new(@"\bto\s+", IgnoreCase);
    private static readonly Regex AcquisitionQualifier = new(@"\b(?:from|in|at|within)\s+", IgnoreCase);
    private static readonly Regex LastItemWord = new(@"[\p{L}'-]+\s*$");
    private static readonly Regex Provider = new(@"\bfrom\s+", IgnoreCase);
    private static readonly Regex ProviderRole = new(@"^\s+(?:shamans?|merchants?|traders?|vendors?|shopkeepers?)\b", IgnoreCase);
    private const string ProperPlace = @"[\p{Lu}][\p{L}'-]*(?: [\p{Lu}][\p{L}'-]*)*";
    private static readonly Regex LocalVenue = new(@"\b(?i:into|in|at|within)\s+(?:(?i:the)\s+)?(?<venue>" + ProperPlace + @")");
    private static readonly Regex CampArea = new(@"\b(?i:(?:their|the) (?:camp|hideout|lair) (?:is|lies) (?:in|on|within) (?:the )?(?:(?:northern|southern|eastern|western|central) )?)(?<area>" + ProperPlace + @")(?=[.!?;]|$)");

    internal readonly record struct Handoff(string Person, string Item);

    /** <summary>Separates the acquisition site from a named recipient's location.</summary> */
    private Handoff? ReadHandoff(string verb, ref string body, out string recipientDestination)
    {
        recipientDestination = null;
        if (AcquisitionVerb.IsMatch(verb))
        {
            var contact = AcquireFor.Match(body);
            if (!contact.Success) return null;
            var locations = new List<string>();
            int afterContact = contact.Index + contact.Length;
            var sourceAfterContact = Provider.Match(body, afterContact);
            int recipientEnd = sourceAfterContact.Success ? sourceAfterContact.Index : body.Length;
            ReadLinkedPlaces(body[afterContact..recipientEnd], locations);
            string item = ItemBeforeContact(body, contact);
            // A location attached to the recipient says where to take the goods.
            body = body[..contact.Groups["person"].Index].TrimEnd() +
                (sourceAfterContact.Success ? " " + body[sourceAfterContact.Index..] : "");
            if (locations.Count != 1 || item.Length == 0) return null;
            recipientDestination = locations[0];
            return ContactKey(contact, item);
        }
        if (!DeliveryVerb.IsMatch(verb)) return null;
        var recipient = DeliverTo.Match(body);
        string delivered = recipient.Success ? ItemBeforeContact(body, recipient) : null;
        // A named origin can describe the goods. The receiving end governs the delivery row.
        var target = recipient.Success ? DeliveryTarget.Matches(body[..recipient.Groups["person"].Index]).LastOrDefault() : DeliveryTarget.Match(body);
        if (target is { Success: true }) body = body[target.Index..];
        else
        {
            var origin = Provider.Match(body);
            if (origin.Success) body = body[..origin.Index];
        }
        return !string.IsNullOrEmpty(delivered) ? ContactKey(recipient, delivered) : null;
    }

    private static string ItemBeforeContact(string body, Match contact)
    {
        var qualifier = AcquisitionQualifier.Match(body);
        return qualifier.Success && qualifier.Index < contact.Index
            ? LastItemWord.Match(body[..qualifier.Index]).Value.Trim() : contact.Groups["item"].Value;
    }

    private static Handoff ContactKey(Match match, string item) => new(match.Groups["person"].Value.ToUpperInvariant(), item.ToUpperInvariant());

    /** <summary>Returns a delivery destination only for a recipient and item with one documented location.</summary> */
    internal static string DeliveryDestination(InstructionLocation instruction,
        IReadOnlyDictionary<Handoff, HashSet<string>> recipients) =>
        !instruction.Alternative && instruction.Recipient is { } recipient && instruction.RecipientDestination == null &&
        recipients.TryGetValue(recipient, out var places) && places.Count == 1 ? places.First() : null;

    /** <summary>Resolves merchants and other explicitly named local providers in purchase instructions.</summary> */
    private void ReadAcquisitionSource(string body, List<string> known)
    {
        foreach (Match source in Provider.Matches(body))
        {
            string provider = body[(source.Index + source.Length)..];
            var place = MatchPlace(provider);
            if (place.Id == null || !ProviderRole.IsMatch(provider[place.Name.Length..])) continue;
            known.Add(place.Id);
            return;
        }
    }

    /** <summary>Inherits an active chapter's location when the objective repeats its named venue.</summary> */
    internal string ChapterVenue(string detail, string chapter)
    {
        if (string.IsNullOrEmpty(chapter)) return null;
        string venue = LocalVenue.Match(detail).Groups["venue"].Value;
        if (venue.Length == 0) return null;
        var instructions = Locations(chapter);
        if (instructions.Any(instruction => instruction.Alternative)) return null;
        var destinations = instructions.Where(instruction => instruction.Destination != null &&
                LocalVenue.Matches(instruction.Detail).Any(match => match.Groups["venue"].Value == venue))
            .Select(instruction => instruction.Destination).Distinct().Take(2).ToArray();
        return destinations.Length == 1 ? destinations[0] : null;
    }

    /** <summary>Reads a named search area from the Journal without exposing the marker's centre.</summary> */
    internal static string NamedCampArea(string description) => CampArea.Match(Clean(description)).Groups["area"].Value;
}

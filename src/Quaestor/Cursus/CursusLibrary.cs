using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VagrusQuaestor;

/**
    <summary>Persists named itinerary definitions independently of campaign progress.</summary>
*/
internal sealed class CursusLibrary
{
    internal const string DefaultId = "default";
    internal const int NameLimit = 20;
    /**
        <summary>One saved named route with a revision used to associate campaign checkpoints with route changes.</summary>
    */
    internal sealed class Entry
    {
        public Entry(string id, string name, string[] stops, bool loop, int revision)
        {
            Id = id;
            Name = name;
            Stops = stops;
            Loop = loop;
            Revision = revision;
        }

        public string Id { get; }
        public string Name { get; }
        public string[] Stops { get; }
        public bool Loop { get; }
        public int Revision { get; }
    }

    /**
        <summary>Versioned JSON container for the named route library.</summary>
    */
    internal sealed class Document
    {
        public Document(int schema, Entry[] lists)
        {
            Schema = schema;
            Lists = lists;
        }

        public int Schema { get; }
        public Entry[] Lists { get; }
    }

    private readonly string path;
    private Entry[] entries;

    internal CursusLibrary(string path) => this.path = path;

    internal IReadOnlyList<Entry> Entries => entries ??= Read();

    internal Entry Find(string id) => id == null ? null : Entries.FirstOrDefault(entry => entry.Id == id);

    /**
        <summary>Seeds Default from a legacy checkpoint once, preserving any later saved definition.</summary>
    */
    internal Entry ImportDefault(TradeItinerary route, bool loop)
    {
        var entry = Find(DefaultId);
        return entry.Revision == 0 ? Save(DefaultId, route, loop) : entry;
    }

    /**
        <summary>Persists the edited stop order and loop setting under the same route identity.</summary>
    */
    internal Entry Save(string id, TradeItinerary route, bool loop)
    {
        var old = Find(id) ?? throw new InvalidOperationException("The selected route no longer exists.");
        if (old.Revision != 0 && Matches(old, route, loop)) return old;
        var entry = new Entry(old.Id, old.Name, StopsOf(route), loop, checked(old.Revision + 1));
        Write(Entries.Select(item => item.Id == id ? entry : item).ToArray());
        return entry;
    }

    internal Entry Create(string name, TradeItinerary route, bool loop) => Create(name, StopsOf(route), loop);

    /**
        <summary>Copies the saved definition, so unsaved edits cannot leak into a new route.</summary>
    */
    internal Entry Copy(string id, string name)
    {
        var source = Find(id) ?? throw new InvalidOperationException("The selected route no longer exists.");
        return Create(name, source.Stops, source.Loop);
    }

    internal void Delete(string id)
    {
        if (id == DefaultId || Find(id) == null) throw new InvalidOperationException("This route cannot be deleted.");
        Write(Entries.Where(entry => entry.Id != id).ToArray());
    }

    internal static bool Matches(Entry entry, TradeItinerary route, bool loop) =>
        entry.Loop == loop && entry.Stops.SequenceEqual(route.Where(stop => stop != TradeItinerary.ComitatusMarker));

    /**
        <summary>Positions the Comitatus before its current settlement or after the closest reachable route stop.</summary>
        <param name="entry">Saved itinerary without a position marker.</param>
        <param name="currentSettlement">Settlement UID while inside a settlement, or null during travel.</param>
        <param name="distance">Returns the movement cost to a market, or null when unreachable.</param>
    */
    internal static TradeItinerary PlaceMarker(Entry entry, string currentSettlement, Func<string, int?> distance)
    {
        var itinerary = new TradeItinerary(string.Join(",", entry.Stops));
        if (currentSettlement != null && itinerary.IndexOf(currentSettlement) is int current && current > 0)
        {
            itinerary.Move(0, current - 1);
            return itinerary;
        }
        int nearest = 0;
        int best = int.MaxValue;
        foreach (int index in itinerary.EffectiveStopIndices(entry.Loop))
        {
            if (distance(itinerary[index]) is not int steps || steps < 0 || steps >= best) continue;
            nearest = index;
            best = steps;
        }
        itinerary.Move(0, nearest);
        return itinerary;
    }

    private Entry Create(string name, string[] stops, bool loop)
    {
        name = name?.Trim();
        if (!ValidName(name)) throw new ArgumentException($"Enter a name of up to {NameLimit} characters.");
        if (Entries.Any(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A route with that name already exists.");
        var entry = new Entry(Guid.NewGuid().ToString("N"), name, stops.ToArray(), loop, 1);
        Write(Entries.Append(entry).ToArray());
        return entry;
    }

    private static string[] StopsOf(TradeItinerary route) =>
        route.Where(stop => stop != TradeItinerary.ComitatusMarker).ToArray();

    private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name == name.Trim() &&
        new StringInfo(name).LengthInTextElements <= NameLimit && !name.Any(char.IsControl);

    private Entry[] Read()
    {
        if (!File.Exists(path)) return new[] { new Entry(DefaultId, "Default", Array.Empty<string>(), false, 0) };
        var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path));
        if (document is not { Schema: 1, Lists: { } lists } ||
            lists.Any(entry => entry == null || string.IsNullOrEmpty(entry.Id) || !ValidName(entry.Name) ||
                entry.Revision < 0 || entry.Stops == null || entry.Stops.Any(stop => string.IsNullOrWhiteSpace(stop) ||
                    stop == TradeItinerary.ComitatusMarker || stop.Contains(','))) ||
            lists.Select(entry => entry.Id).Distinct().Count() != lists.Length ||
            lists.Select(entry => entry.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != lists.Length ||
            !lists.Any(entry => entry.Id == DefaultId && entry.Name == "Default"))
            throw new InvalidDataException("Invalid or unsupported Cursus library.");
        return lists;
    }

    private void Write(Entry[] next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Document(1, next)));
            File.Move(temporary, path, true);
            entries = next;
        }
        finally { File.Delete(temporary); }
    }
}

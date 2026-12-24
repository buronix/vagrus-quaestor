using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VagrusQuaestor;

/**
    <summary>Stores Quaestor route snapshots by native save fingerprint in a separate directory.</summary>
*/
internal sealed partial class RouteCheckpointStore
{
    internal const int CurrentSchema = 3;

    /**
        <summary>Route and progress snapshot associated with a native save fingerprint, including the selected library revision.</summary>
    */
    internal sealed class Checkpoint
    {
        public int Schema { get; set; } = CurrentSchema;
        public string Route { get; set; }
        public bool Loop { get; set; }
        public string PendingDeparture { get; set; }
        public string ListId { get; set; }
        public int? ListRevision { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TradeVisit Trades { get; set; }
    }

    /** <summary>Confirmed transactions tied to a single settlement visit and exact native checkpoint.</summary> */
    internal sealed class TradeVisit
    {
        public string Market { get; set; }
        public int Day { get; set; }
        public Dictionary<string, VisitPurchase> Purchases { get; set; } = new();
        public Dictionary<string, decimal> Sales { get; set; } = new();

        internal bool Matches(string market, int day) => Market == market && Day == day;
    }

    internal readonly record struct VisitPurchase(int Units, decimal UnitCost, int Remaining);

    private readonly string directory;
    private readonly object gate = new();

    public RouteCheckpointStore(string directory) => this.directory = directory;

    /**
        <summary>Hashes the native save bytes to identify the matching external checkpoint without changing the save.</summary>
    */
    public static string FingerprintFile(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(file));
    }

    /**
        <summary>Loads the route checkpoint associated with the exact native save fingerprint.</summary>
    */
    public Checkpoint Read(string fingerprint)
    {
        string name = CheckpointName(fingerprint);
        lock (gate)
        {
            string path = Path.Combine(directory, name);
            if (!File.Exists(path)) path = Path.Combine(Orphans, name);
            return File.Exists(path) ? ReadFile(path) : null;
        }
    }

    /**
        <summary>Writes the checkpoint through a temporary file before replacing the previous sidecar.</summary>
    */
    public void Write(string fingerprint, Checkpoint checkpoint)
    {
        string name = CheckpointName(fingerprint);
        lock (gate)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, name);
            string orphan = Path.Combine(Orphans, name);
            // A downgraded plugin must preserve a checkpoint written in a newer format.
            if (File.Exists(path)) ReadFile(path);
            if (File.Exists(orphan)) ReadFile(orphan);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var current = new Checkpoint
                {
                    // Version 2 readers can still load Default and ignore its optional association fields.
                    Schema = checkpoint.ListId == CursusLibrary.DefaultId ||
                        (checkpoint.ListId == null && checkpoint.Schema < CurrentSchema) ? 2 : CurrentSchema,
                    Route = checkpoint.Route,
                    Loop = checkpoint.Loop,
                    PendingDeparture = checkpoint.PendingDeparture,
                    ListId = checkpoint.ListId,
                    ListRevision = checkpoint.ListRevision,
                    Trades = checkpoint.Trades
                };
                File.WriteAllText(temporary, JsonSerializer.Serialize(current));
                File.Move(temporary, path, true);
            }
            finally { File.Delete(temporary); }
        }
    }

    private static Checkpoint ReadFile(string path)
    {
        using var file = File.OpenRead(path);
        using var document = JsonDocument.Parse(file);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(nameof(Checkpoint.Schema), out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int schema) || schema is not (1 or 2 or CurrentSchema))
            throw new InvalidDataException("Missing or unsupported Cursus checkpoint schema.");

        if (!root.TryGetProperty(nameof(Checkpoint.Route), out var route) || route.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(route.GetString()))
            throw new InvalidDataException("Missing Cursus itinerary.");
        string itinerary = route.GetString();
        var stops = itinerary.Split(',');
        if (stops.Count(stop => stop == TradeItinerary.ComitatusMarker) != 1 || stops.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid Cursus itinerary.");
        bool loop = false;
        if (root.TryGetProperty(nameof(Checkpoint.Loop), out var loopValue))
        {
            if (loopValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Invalid Cursus Loop flag.");
            loop = loopValue.GetBoolean();
        }
        string pending = null;
        if (schema >= 2 && root.TryGetProperty(nameof(Checkpoint.PendingDeparture), out var departure))
        {
            if (departure.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                throw new InvalidDataException("Invalid Cursus departure.");
            pending = departure.GetString();
        }
        string listId = null;
        int? revision = null;
        // Association metadata is optional so a legacy native save keeps its exact route and cursor.
        if (schema >= 2 && root.TryGetProperty(nameof(Checkpoint.ListId), out var id) && id.ValueKind == JsonValueKind.String &&
            (schema == CurrentSchema || id.GetString() == CursusLibrary.DefaultId) &&
            root.TryGetProperty(nameof(Checkpoint.ListRevision), out var savedRevision) &&
            savedRevision.ValueKind == JsonValueKind.Number && savedRevision.TryGetInt32(out int parsed) && parsed >= 0)
        {
            listId = id.GetString();
            revision = parsed;
        }
        return new Checkpoint
        {
            Schema = schema,
            Route = itinerary,
            Loop = loop,
            PendingDeparture = pending,
            ListId = listId,
            ListRevision = revision,
            Trades = ReadTrades(root)
        };
    }

    /** <summary>Reads optional transaction evidence while keeping legacy route checkpoints compatible.</summary> */
    private static TradeVisit ReadTrades(JsonElement root)
    {
        if (!root.TryGetProperty(nameof(Checkpoint.Trades), out var value) || value.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var trades = value.Deserialize<TradeVisit>();
            if (trades == null || string.IsNullOrWhiteSpace(trades.Market) || trades.Day < 0 ||
                trades.Purchases == null || trades.Sales == null ||
                trades.Purchases.Any(item => string.IsNullOrWhiteSpace(item.Key) || item.Value.Units <= 0 ||
                    item.Value.UnitCost <= 0 || item.Value.Remaining < 0) ||
                trades.Sales.Any(item => string.IsNullOrWhiteSpace(item.Key) || item.Value <= 0)) return null;
            return trades;
        }
        catch (JsonException) { return null; }
    }

    private static bool IsFingerprint(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static string CheckpointName(string fingerprint) => IsFingerprint(fingerprint)
        ? fingerprint.ToUpperInvariant() + ".json" : throw new ArgumentException("Invalid save fingerprint.", nameof(fingerprint));
}

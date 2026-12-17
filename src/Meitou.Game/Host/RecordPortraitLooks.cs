using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Game.Rendering.Characters;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace Meitou.Game.Host;

/// <summary>
/// The looks of the CHARACTER records whose portraits code mods show (<see cref="Ui.RecordPortraits"/>): each rolled once from the record's id on a
/// worker, then listed as a hidden instance under a key of its own, from which the renderer draws the record's atlas cell. The looks come from the
/// population data, which a server's replica keeps without running a population of its own.
/// </summary>
sealed class RecordPortraitLooks
{
    /// <summary>
    /// The draw key's bit of a record's hidden instance (bits 53 to 55 mark a character's other instances); the rest is the record's number here.
    /// </summary>
    internal const long KeyBit = 1L << 52;

    /// <summary>
    /// The camera serial of an animal record's portrait (engine choice): yaw 0 (17750 mod 500 = 250) and a pitch of about 5 degrees (17750 mod 252 =
    /// 110), the front view the race's <c>portrait offset</c> is placed for. The original's camera aims at the head bone plus that offset
    /// (<c>FUN_14084b890</c>, docs/game/ui-screens.md "Camera"), so an animal at a wide serial's yaw shows its head beside the cell or none of it.
    /// </summary>
    const uint AnimalSerial = 17750;

    /// <summary>
    /// A record asked for: its number (its draw key's low bits), the number that turns its portrait camera, and its look being made (null: none).
    /// </summary>
    sealed record Entry(int Number, uint Serial, Task<CharacterAppearance?> Look);

    /// <summary>
    /// The game data the looks are rolled from (null: none loaded).
    /// </summary>
    readonly Func<GameDatabase?> _databaseSource;

    /// <summary>
    /// The looks the records' are rolled by (null: none yet).
    /// </summary>
    readonly Func<IAppearanceSource?> _appearancesSource;

    /// <summary>
    /// The records the interface shows, with their atlas cells.
    /// </summary>
    readonly Func<IReadOnlyList<(string Record, int Cell)>> _wantedSource;

    /// <summary>
    /// Starts making a look (on a worker in the game).
    /// </summary>
    readonly Func<Func<CharacterAppearance?>, Task<CharacterAppearance?>> _startLoad;

    /// <summary>
    /// The records asked for so far, by string id.
    /// </summary>
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// The game data <see cref="_entries"/>' looks were made from.
    /// </summary>
    GameDatabase? _database;

    /// <summary>
    /// The game's looks: the host's data, its population data's looks (else its population's), and its interface's records.
    /// </summary>
    internal RecordPortraitLooks(GameHost host)
        : this(
            () => host.Scene.Database,
            () => ResolveAppearances(host.PopData, host.Population),
            () => host.Player.RecordPortraits.Wanted)
    {
    }

    /// <summary>
    /// Looks over the given sources; <paramref name="startLoad"/> makes a look (default: on a worker, <see cref="Task.Run{TResult}(Func{TResult})"/>).
    /// </summary>
    internal RecordPortraitLooks(
        Func<GameDatabase?> databaseSource,
        Func<IAppearanceSource?> appearancesSource,
        Func<IReadOnlyList<(string Record, int Cell)>> wantedSource,
        Func<Func<CharacterAppearance?>, Task<CharacterAppearance?>>? startLoad = null)
    {
        _databaseSource = databaseSource;
        _appearancesSource = appearancesSource;
        _wantedSource = wantedSource;
        _startLoad = startLoad ?? Task.Run;
    }

    /// <summary>
    /// The looks to roll records by: the population data's, which a server's replica keeps without a population of its own, else the population's.
    /// </summary>
    internal static IAppearanceSource? ResolveAppearances(PopulationData? popData, PopulationSystem? population) =>
        popData?.Appearances ?? population?.Data.Appearances;

    /// <summary>
    /// Asks <paramref name="characters"/> for the portrait of every record the interface shows whose look is ready, in the record's cell.
    /// </summary>
    internal void AddRequests(CharacterRenderer characters) => AddRequests(characters.PortraitRequests);

    /// <summary>
    /// Adds to <paramref name="requests"/> the portrait of every record the interface shows whose look is ready, in the record's cell.
    /// </summary>
    internal void AddRequests(List<PortraitRequest> requests)
    {
        foreach (var (record, cell) in _wantedSource())
        {
            if (Ready(record) is { } entry) requests.Add(new PortraitRequest(KeyBit | (uint)entry.Number, cell, entry.Serial));
        }
    }

    /// <summary>
    /// Lists the shown records whose look is ready, hidden at <paramref name="eye"/>: the renderer builds and poses them for their portraits alone.
    /// </summary>
    internal void AddInstances(CharacterDrawList list, Vector3 eye)
    {
        foreach (var (record, _) in _wantedSource())
        {
            if (Ready(record) is { Look.Result: { } look } entry)
                list.Add(new CharacterInstance(KeyBit | (uint)entry.Number, look, eye, 0, []) { Hidden = true });
        }
    }

    /// <summary>
    /// <paramref name="record"/>'s entry once its look is made (the first ask starts it); null while it is not, or when it has none.
    /// </summary>
    Entry? Ready(string record)
    {
        var database = _databaseSource();
        if (!ReferenceEquals(_database, database))
        {
            _entries.Clear();
            _database = database;
        }

        if (!_entries.TryGetValue(record, out var entry)) _entries[record] = entry = Begin(record);
        return entry.Look is { IsCompletedSuccessfully: true, Result: not null } ? entry : null;
    }

    /// <summary>
    /// A new entry for <paramref name="record"/>, its look rolled on a worker from the record's id (the same face every time); no look for a
    /// record that is not a CHARACTER or ANIMAL_CHARACTER, or without the population's looks.
    /// </summary>
    Entry Begin(string record)
    {
        ulong hash = Rng.StableHash(record);
        var looks = _appearancesSource();
        var type = _database?.Find(record)?.Type;
        bool character = type is FcsRecordType.Character or FcsRecordType.AnimalCharacter;
        if (!character) Console.Error.WriteLine($"ui        portrait: '{record}' is not a CHARACTER record");

        var look = character && looks is not null
            ? _startLoad(() => looks.Create(record, null, unchecked((int)hash)))
            : Task.FromResult<CharacterAppearance?>(null);
        uint serial = type == FcsRecordType.AnimalCharacter ? AnimalSerial : unchecked((uint)(hash >> 32));
        return new Entry(_entries.Count, serial, look);
    }
}

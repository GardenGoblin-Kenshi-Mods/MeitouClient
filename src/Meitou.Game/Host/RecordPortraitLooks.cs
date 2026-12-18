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
/// worker, then listed as a hidden instance under a key of its own, from which the renderer draws the record's atlas cell. Entries are never cached
/// while no looks exist, and are made again for each new session or world.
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
    /// The shown session's world epoch (<see cref="ClientSession.Epoch"/>): a new world, a load or a server joined or left.
    /// </summary>
    readonly Func<long> _sessionEpochSource;

    /// <summary>
    /// The host's world count (<see cref="GameSaves.WorldEpoch"/>).
    /// </summary>
    readonly Func<int> _worldEpochSource;

    /// <summary>
    /// The records the interface shows, with their atlas cells.
    /// </summary>
    readonly Func<IReadOnlyList<(string Record, int Cell)>> _wantedSource;

    /// <summary>
    /// Starts making a look (on a worker in the game).
    /// </summary>
    readonly Func<Func<CharacterAppearance?>, Task<CharacterAppearance?>> _startLoad;

    /// <summary>
    /// The records asked for in the current scope, by string id.
    /// </summary>
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// The game data <see cref="_entries"/>' looks were made from.
    /// </summary>
    GameDatabase? _database;

    /// <summary>
    /// The looks <see cref="_entries"/>' were made by.
    /// </summary>
    IAppearanceSource? _appearances;

    /// <summary>
    /// The session epoch <see cref="_entries"/> belong to.
    /// </summary>
    long _sessionEpoch;

    /// <summary>
    /// The world epoch <see cref="_entries"/> belong to.
    /// </summary>
    int _worldEpoch;

    /// <summary>
    /// The next entry's number: it only grows, so a record made again in a new scope never takes a draw key the renderer still remembers for a cell.
    /// </summary>
    int _nextNumber;

    /// <summary>
    /// The game's looks: the host's data, its population's looks, its session and world epochs and its interface's records.
    /// </summary>
    internal RecordPortraitLooks(GameHost host)
        : this(
            () => host.Scene.Database,
            () => host.Population?.Data.Appearances,
            () => host.Session?.Epoch ?? 0,
            () => host.Saves.WorldEpoch,
            () => host.Player.RecordPortraits.Wanted)
    {
    }

    /// <summary>
    /// Looks over the given sources; <paramref name="startLoad"/> makes a look (default: on a worker, <see cref="Task.Run{TResult}(Func{TResult})"/>).
    /// </summary>
    internal RecordPortraitLooks(
        Func<GameDatabase?> databaseSource,
        Func<IAppearanceSource?> appearancesSource,
        Func<long> sessionEpochSource,
        Func<int> worldEpochSource,
        Func<IReadOnlyList<(string Record, int Cell)>> wantedSource,
        Func<Func<CharacterAppearance?>, Task<CharacterAppearance?>>? startLoad = null)
    {
        _databaseSource = databaseSource;
        _appearancesSource = appearancesSource;
        _sessionEpochSource = sessionEpochSource;
        _worldEpochSource = worldEpochSource;
        _wantedSource = wantedSource;
        _startLoad = startLoad ?? Task.Run;
    }

    /// <summary>
    /// Asks <paramref name="characters"/> for the portrait of every record the interface shows whose look is ready, in the record's cell.
    /// </summary>
    internal void AddRequests(CharacterRenderer characters) => AddRequests(characters.PortraitRequests);

    /// <summary>
    /// Adds to <paramref name="requests"/> the portrait of every record the interface shows whose look is ready, in the record's cell.
    /// </summary>
    internal void AddRequests(List<PortraitRequest> requests)
    {
        SyncScope();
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
        SyncScope();
        foreach (var (record, _) in _wantedSource())
        {
            if (Ready(record) is { Look.Result: { } look } entry)
                list.Add(new CharacterInstance(KeyBit | (uint)entry.Number, look, eye, 0, []) { Hidden = true });
        }
    }

    /// <summary>
    /// Forgets the entries when the game data, the looks, the session's epoch or the world epoch has changed since they were made: a new game,
    /// a load, or a server joined or left.
    /// </summary>
    void SyncScope()
    {
        var database = _databaseSource();
        var appearances = _appearancesSource();
        long sessionEpoch = _sessionEpochSource();
        int worldEpoch = _worldEpochSource();
        if (ReferenceEquals(_database, database) && ReferenceEquals(_appearances, appearances)
            && _sessionEpoch == sessionEpoch && _worldEpoch == worldEpoch)
        {
            return;
        }

        _entries.Clear();
        _database = database;
        _appearances = appearances;
        _sessionEpoch = sessionEpoch;
        _worldEpoch = worldEpoch;
    }

    /// <summary>
    /// <paramref name="record"/>'s entry once its look is made (the first ask starts it); null while it is not, or when it has none. Nothing is kept
    /// while there is no game data or no looks, so the record is asked again once they exist.
    /// </summary>
    Entry? Ready(string record)
    {
        if (_database is null || _appearances is null) return null;

        if (!_entries.TryGetValue(record, out var entry)) _entries[record] = entry = Begin(record, _database, _appearances);
        return entry.Look is { IsCompletedSuccessfully: true, Result: not null } ? entry : null;
    }

    /// <summary>
    /// A new entry for <paramref name="record"/>, its look rolled by <paramref name="looks"/> from the record's id (the same face every time); no look
    /// for a record that is not a CHARACTER or ANIMAL_CHARACTER.
    /// </summary>
    Entry Begin(string record, GameDatabase database, IAppearanceSource looks)
    {
        ulong hash = Rng.StableHash(record);
        var type = database.Find(record)?.Type;
        bool character = type is FcsRecordType.Character or FcsRecordType.AnimalCharacter;
        if (!character) Console.Error.WriteLine($"ui        portrait: '{record}' is not a CHARACTER record");

        var look = character
            ? _startLoad(() => looks.Create(record, null, unchecked((int)hash)))
            : Task.FromResult<CharacterAppearance?>(null);
        uint serial = type == FcsRecordType.AnimalCharacter ? AnimalSerial : unchecked((uint)(hash >> 32));
        return new Entry(unchecked(_nextNumber++), serial, look);
    }
}

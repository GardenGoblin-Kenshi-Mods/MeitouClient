using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Game.Host;
using Meitou.Game.Rendering.Characters;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation.Population;

namespace Meitou.Tests.Ui;

/// <summary>
/// Cache lifecycle of the looks behind the record portraits code mods show (<see cref="RecordPortraitLooks"/>): never cached as missing while no
/// looks exist, and made again with distinct draw keys when the session, world or appearances source changes.
/// </summary>
public class RecordPortraitLooksTests
{
    /// <summary>
    /// A synthetic CHARACTER record.
    /// </summary>
    const string Hiver = "hiver-drone.mod";

    /// <summary>
    /// A synthetic record that is not a character.
    /// </summary>
    const string Sword = "sword.mod";

    /// <summary>
    /// A synthetic RACE record the fake looks use.
    /// </summary>
    const string RaceId = "race.mod";

    /// <summary>
    /// An appearance source that counts its rolls and makes a bare look of <see cref="RaceId"/>.
    /// </summary>
    sealed class CountingLooks(GameDatabase db) : IAppearanceSource
    {
        /// <summary>
        /// The records rolled, in order.
        /// </summary>
        public List<string> Rolled { get; } = [];

        /// <inheritdoc/>
        public CharacterAppearance? Create(string recordId, string? factionId, int seed)
        {
            Rolled.Add(recordId);
            return new CharacterAppearance { Race = db.Find(RaceId)! };
        }
    }

    /// <summary>
    /// The scope inputs a test changes between polls.
    /// </summary>
    sealed class Scope
    {
        /// <summary>
        /// The game data, or null while none is loaded.
        /// </summary>
        public GameDatabase? Database;

        /// <summary>
        /// The looks, or null while none exist.
        /// </summary>
        public IAppearanceSource? Looks;

        /// <summary>
        /// The session's epoch.
        /// </summary>
        public long SessionEpoch = 1;

        /// <summary>
        /// The host's world epoch.
        /// </summary>
        public int WorldEpoch = 1;

        /// <summary>
        /// The records the interface shows, with their cells.
        /// </summary>
        public List<(string Record, int Cell)> Wanted = [];
    }

    /// <summary>
    /// A game database holding the synthetic records.
    /// </summary>
    static GameDatabase Database()
    {
        var file = new FcsFile();
        file.Records.Add(new FcsRecord { StringId = RaceId, Flags = 0x10, Name = "Hive", RecordType = FcsRecordType.Race });
        file.Records.Add(new FcsRecord { StringId = Hiver, Flags = 0x10, Name = "Drone", RecordType = FcsRecordType.Character });
        file.Records.Add(new FcsRecord { StringId = Sword, Flags = 0x10, Name = "Sword", RecordType = FcsRecordType.Item });
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return db;
    }

    /// <summary>
    /// Looks over <paramref name="scope"/>, each made at once on the calling thread (no worker), so a poll sees it ready.
    /// </summary>
    static RecordPortraitLooks Looks(Scope scope) =>
        new(() => scope.Database, () => scope.Looks, () => scope.SessionEpoch, () => scope.WorldEpoch, () => scope.Wanted,
            static work => Task.FromResult(work()));

    /// <summary>
    /// One poll as a frame makes it: the portrait requests, then the hidden instances.
    /// </summary>
    static (List<PortraitRequest> Requests, List<CharacterInstance> Instances) Poll(RecordPortraitLooks looks)
    {
        var requests = new List<PortraitRequest>();
        looks.AddRequests(requests);
        var list = new CharacterDrawList();
        looks.AddInstances(list, Vector3.Zero);
        return (requests, list.Items);
    }

    [Fact]
    public void Unavailable_appearances_do_not_poison_cache_and_succeed_once_available()
    {
        var db = Database();
        var scope = new Scope { Database = db, Looks = null, Wanted = [(Hiver, 40)] };
        var looks = Looks(scope);

        var (requests, instances) = Poll(looks);
        Assert.Empty(requests);
        Assert.Empty(instances);

        // No looks yet in a later frame either: still nothing, and still nothing cached.
        (requests, instances) = Poll(looks);
        Assert.Empty(requests);
        Assert.Empty(instances);

        var source = new CountingLooks(db);
        scope.Looks = source;
        (requests, instances) = Poll(looks);

        Assert.Equal([Hiver], source.Rolled);
        Assert.Single(requests);
        Assert.Single(instances);
    }

    [Fact]
    public void Session_epoch_change_refreshes_cache_with_distinct_monotonic_draw_keys()
    {
        var db = Database();
        var source = new CountingLooks(db);
        var scope = new Scope { Database = db, Looks = source, Wanted = [(Hiver, 40)] };
        var looks = Looks(scope);

        var (first, _) = Poll(looks);
        var (again, _) = Poll(looks);
        Assert.Equal(first.Single().Key, again.Single().Key);
        Assert.Single(source.Rolled);

        scope.SessionEpoch = 2;
        var (requests, instances) = Poll(looks);

        Assert.Equal([Hiver, Hiver], source.Rolled);
        long key = requests.Single().Key;
        Assert.NotEqual(first.Single().Key, key);
        Assert.NotEqual(0, key & RecordPortraitLooks.KeyBit);
        Assert.Equal(key, instances.Single().Key);
    }

    [Fact]
    public void World_epoch_or_appearances_change_refreshes_cache_cleanly()
    {
        var db = Database();
        var source = new CountingLooks(db);
        var scope = new Scope { Database = db, Looks = source, Wanted = [(Hiver, 40)] };
        var looks = Looks(scope);

        long first = Poll(looks).Requests.Single().Key;

        scope.WorldEpoch = 2;
        long afterWorld = Poll(looks).Requests.Single().Key;
        Assert.NotEqual(first, afterWorld);
        Assert.Equal(2, source.Rolled.Count);

        var other = new CountingLooks(db);
        scope.Looks = other;
        long afterLooks = Poll(looks).Requests.Single().Key;
        Assert.NotEqual(afterWorld, afterLooks);
        Assert.NotEqual(first, afterLooks);
        Assert.Equal([Hiver], other.Rolled);
    }

    [Fact]
    public void Non_character_record_is_cached_as_null_without_retrying_until_session_changes()
    {
        var db = Database();
        var source = new CountingLooks(db);
        var scope = new Scope { Database = db, Looks = source, Wanted = [(Sword, 40)] };
        var looks = Looks(scope);

        for (int i = 0; i < 3; i++)
        {
            var (requests, instances) = Poll(looks);
            Assert.Empty(requests);
            Assert.Empty(instances);
        }

        Assert.Empty(source.Rolled);
    }
}

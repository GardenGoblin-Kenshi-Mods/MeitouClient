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
/// The looks behind the record portraits code mods show (<see cref="RecordPortraitLooks"/>): read from the population data a multiplayer replica
/// keeps without running a population of its own.
/// </summary>
public class RecordPortraitLooksTests
{
    /// <summary>
    /// A synthetic CHARACTER record.
    /// </summary>
    const string Hiver = "hiver-drone.mod";

    /// <summary>
    /// A synthetic ANIMAL_CHARACTER record.
    /// </summary>
    const string Beak = "beak-thing.mod";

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
    /// A game database holding the synthetic records.
    /// </summary>
    static GameDatabase Database()
    {
        var file = new FcsFile();
        file.Records.Add(new FcsRecord { StringId = RaceId, Flags = 0x10, Name = "Hive", RecordType = FcsRecordType.Race });
        file.Records.Add(new FcsRecord { StringId = Hiver, Flags = 0x10, Name = "Drone", RecordType = FcsRecordType.Character });
        file.Records.Add(new FcsRecord { StringId = Beak, Flags = 0x10, Name = "Beak Thing", RecordType = FcsRecordType.AnimalCharacter });
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return db;
    }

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
    public void Resolves_appearances_from_PopData_when_Population_is_null()
    {
        var db = Database();
        var source = new CountingLooks(db);
        var data = new PopulationData { Db = db, Sites = [], Factions = [], Appearances = source };

        // A replica keeps the population data but runs no population of its own.
        Assert.Same(source, RecordPortraitLooks.ResolveAppearances(data, null));
        Assert.Null(RecordPortraitLooks.ResolveAppearances(null, null));

        // A game that runs its own population still finds the looks through it.
        var population = new PopulationSystem(data, new PopulationSettings { Background = false });
        Assert.Same(source, RecordPortraitLooks.ResolveAppearances(null, population));

        List<(string Record, int Cell)> wanted = [(Hiver, 40), (Beak, 41)];
        var looks = new RecordPortraitLooks(
            () => db,
            () => RecordPortraitLooks.ResolveAppearances(data, null),
            () => wanted,
            static work => Task.FromResult(work()));
        var (requests, instances) = Poll(looks);

        Assert.Equal([40, 41], requests.Select(r => r.Cell));
        Assert.All(requests, r => Assert.NotEqual(0, r.Key & RecordPortraitLooks.KeyBit));
        Assert.Equal(requests.Select(r => r.Key), instances.Select(i => i.Key));
        Assert.All(instances, i => Assert.True(i.Hidden));
    }
}

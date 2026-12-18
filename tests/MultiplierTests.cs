using System;
using System.IO;
using EasierProgression;

static class MultiplierTests
{
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Main()
    {
        var settings = new Settings { DropAmountMultiplier = 50, RareAffixMultiplier = 100, DoubleAffixMultiplier = 100,
            LegendaryMultiplier = 50, EpicMultiplier = 50, MiMultiplier = 50, XpMultiplier = 20, GoldMultiplier = 50 };
        Require(settings.Validate().Count == 0, "Maximum settings must be valid");
        foreach (double invalid in new[] { 0, 49.5, 51 })
            Require(new Settings { DropAmountMultiplier = invalid }.Validate().Count > 0, "Invalid drop rate accepted");

        var db = new Db();
        Record Add(string name, string cls)
        {
            var record = new Record(name, cls, 0, new string[0], new byte[0], new int[0], new int[0],
                                    0, new double[0], new string[0]);
            record.SetStr("Class", cls);
            db.Set(name, record);
            return record;
        }
        foreach (var tier in new[] { "Common", "Rare", "Epic", "Legendary" })
            Add(tier.ToLowerInvariant(), "ArmorTorso").SetStr("itemClassification", tier);

        void Entry(Record table, int index, string item, double weight)
        {
            table.SetStr("lootName" + index, item);
            table.SetNums("lootWeight" + index, new[] { weight }, FieldType.Int);
        }
        var full = Add("full", "LootItemTable_DynWeight");
        Entry(full, 1, "common", 9550);
        Entry(full, 2, "rare", 200);
        Entry(full, 3, "epic", 200);
        Entry(full, 4, "legendary", 50);
        full.SetNums("rareBothPrefixSuffix", new[] { 4900.0 }, FieldType.Int);
        full.SetNums("bothPrefixSuffix", new[] { 10.0 }, FieldType.Int);

        var result = Transforms.BuildRecords(db, settings, _ => { }).Records["full"];
        Require(result.Num("lootWeight1") == 0 && result.Num("lootWeight2") == 0,
                "Epic and Legendary should fill the slot");
        Require(Math.Abs(result.Num("lootWeight3") / result.Num("lootWeight4") - 4) < 0.01,
                "Equal boosts must preserve the original 80/20 split");
        Require(result.Num("rareBothPrefixSuffix") == 49_000_000 && result.Num("bothPrefixSuffix") == 1_000,
                "Rare and double affix weights should stack");

        // The same entry rolls an Epic before level 50 and a Legendary from level 50 onward.
        var levels = Add("levels", "LevelTable");
        levels.SetNums("levels", new[] { 1.0, 50.0 }, FieldType.Int);
        levels.SetStrs("records", new[] { "epic", "legendary" });
        var shared = Add("shared", "LootMasterTable");
        Entry(shared, 1, "common", 9999);
        Entry(shared, 2, "levels", 1);
        settings.EpicMultiplier = settings.MiMultiplier = 1;
        var edited = Transforms.BuildRecords(db, settings, _ => { }).Records["shared"];
        double boost = 10000 * edited.Num("lootWeight2") / (edited.Num("lootWeight1") + edited.Num("lootWeight2"));
        Require(boost > 2 && boost <= 50, "An unchanged Epic target should not cancel the Legendary boost");

        // Exercise the archive filter too. Both reward types live outside the chest directories.
        Record Reward(string name, string equation)
        {
            var record = Add(name, "FixedItemLoot");
            record.SetStr("templateName", "database/templates/fixeditemloot.tpl");
            record.SetStr("numSpawnMinEquation", equation);
            record.SetStr("numSpawnMaxEquation", equation);
            record.SetNums("loot1Chance", new double[] { 1000, 0, 250, 500, 300, 600, 200, 800, 900, 0, 0, 0, 0 }, FieldType.Float);
            record.SetNums("loot2Chance", new double[] { 0, 1000, 750, 500, 700, 400, 800, 200, 100, 1000, 1000, 1000, 1000 }, FieldType.Float);
            record.SetNums("loot3Chance", new[] { 0.0 }, FieldType.Float);
            record.SetStr("loot1Name1", "epic");
            record.SetNums("loot1Weight1", new[] { 10.0 }, FieldType.Int);
            record.SetStr("loot2Name1", "common");
            record.SetNums("loot2Weight1", new[] { 30.0 }, FieldType.Int);
            return record;
        }
        var rewards = new[]
        {
            Reward("records/endlessdungeon/lootchests/chestloottables/chestloot_e01.dbr", "numberOfPlayers*2+2"),
            Reward("records/interactive/totemloot/totem_loot_a01.dbr", "numberOfPlayers*2+5"),
            Reward("records/interactive/devotionloot/devotion_loot_a01.dbr", "numberOfPlayers*1+2"),
        };
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, GameData.Databases[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Arz.Write(path, rewards);
            var loaded = GameData.LoadDatabase(temp.FullName, _ => { });
            foreach (int rate in new[] { 1, 2, 50 })
            {
                var output = Transforms.BuildRecords(loaded, new Settings { DropAmountMultiplier = rate }, _ => { });
                if (rate == 1)
                {
                    Require(output.Records.Count == 0, "A 1x drop rate should leave reward counts unchanged");
                    continue;
                }
                var archive = Path.Combine(temp.FullName, "mod.arz");
                Arz.Write(archive, output.Records.Values);
                var saved = new Db();
                Arz.Read(archive, null, saved);
                foreach (var reward in rewards)
                {
                    var actual = saved.Get(reward.Name);
                    foreach (var key in new[] { "numSpawnMinEquation", "numSpawnMaxEquation" })
                        Require(actual.Str(key) == $"({reward.Str(key)})*{rate}",
                                $"Scale the entire reward formula exactly once for {reward.Name}");
                    foreach (var key in new[] { "loot1Chance", "loot2Chance", "loot3Chance" })
                    {
                        var before = reward.AllNum(key);
                        var after = actual.AllNum(key);
                        Require(after.Count == 13 * rate, "All loot sets must cover the expanded roll count");
                        for (int i = 0; i < after.Count; i++)
                            Require(after[i] == (i / rate < before.Count ? before[i / rate] : 0),
                                    $"Incorrect {key} weight at position {i} in {reward.Name}");
                    }
                    Require(actual.Num("loot1Weight1") == 10 && actual.Num("loot2Weight1") == 30,
                            "Drop amount should preserve the relative item weights");
                }
            }
        }
        finally { temp.Delete(recursive: true); }
        Console.WriteLine("Multiplier tests passed.");
    }
}

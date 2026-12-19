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
        var settings = new Settings { DropAmountMultiplier = 50, BlueprintMultiplier = 50, RareAffixMultiplier = 100, DoubleAffixMultiplier = 100,
            LegendaryMultiplier = 50, EpicMultiplier = 50, MiMultiplier = 50, XpMultiplier = 20, GoldMultiplier = 50 };
        Require(settings.Validate().Count == 0, "Maximum settings must be valid");
        foreach (double invalid in new[] { 0, 49.5, 51 })
            Require(new Settings { DropAmountMultiplier = invalid }.Validate().Count > 0, "Invalid drop rate accepted");
        foreach (double invalid in new[] { 0.99, 50.01, double.NaN, double.PositiveInfinity })
            Require(new Settings { BlueprintMultiplier = invalid }.Validate().Count > 0, "Invalid blueprint rate accepted");
        foreach (var (name, expected) in new[] { ("Vanilla (no changes)", 1.0), ("Light", 1.5), ("Medium", 2.0), ("Generous", 4.0) })
            Require(Settings.FromPairs(Settings.PresetValues(name)).BlueprintMultiplier == expected,
                    $"Unexpected recipe weight for {name}");
        Require(new Settings().BlueprintMultiplier == 2, "New settings should match Medium");
        var savedSettings = new Settings { BlueprintMultiplier = 7.5, Preset = "Generous" }.ToPairs();
        Require(Settings.FromPairs(savedSettings).BlueprintMultiplier == 7.5, "Keep custom recipe weights");
        savedSettings.RemoveAll(pair => pair.Key == "blueprint_multiplier");
        Require(Settings.FromPairs(savedSettings).BlueprintMultiplier == 1, "Old settings must keep vanilla recipe weights");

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

        // A recipe can be behind a level gate and several mixed tables. Its odds against
        // either material must be boosted once, regardless of how deep it is in the tree.
        Add("recipe", "ItemArtifactFormula");
        Add("material", "QuestItem");
        var gate = Add("gate", "LevelTable");
        gate.SetNums("levels", new[] { 1.0, 10.0 }, FieldType.Int);
        gate.SetStrs("records", new[] { "common", "recipe" });
        var inner = Add("inner", "LootItemTable_DynWeight");
        Entry(inner, 1, "gate", 1);
        Entry(inner, 2, "material", 1);
        var outer = Add("outer", "LootMasterTable");
        Entry(outer, 1, "inner", 1);
        Entry(outer, 2, "material", 1);
        var monster = Add("monster", "Monster");
        monster.SetNums("chanceToEquipMisc1", new[] { 20.0 }, FieldType.Float);
        monster.SetStr("lootMisc1Item1", "recipe");
        monster.SetStr("lootMisc1Item2", "material");
        monster.SetNums("chanceToEquipMisc1Item1", new[] { 20.0 }, FieldType.Int);
        monster.SetNums("chanceToEquipMisc1Item2", new[] { 80.0 }, FieldType.Int);
        var recipes = Settings.FromPairs(Settings.Presets[0].Value);
        Require(Transforms.BuildRecords(db, recipes, _ => { }).Records.Count == 0, "Vanilla must leave loot unchanged");
        recipes["blueprint_multiplier"] = 1.25;
        var changes = Transforms.BuildRecords(db, recipes, _ => { }).Records;
        Require(changes.Count == 3, "Only the mixed recipe tables and the monster should change");
        double Ratio(Record r) => r.Num("lootWeight1") / r.Num("lootWeight2");
        Require(Math.Abs(Ratio(changes["inner"]) - 1.25) < 1e-6, "Keep fractional recipe weights");
        Require(Math.Abs(Ratio(changes["outer"]) - 1.125) < 1e-6, "Boost only the recipe portion of a mixed branch");
        Require(changes["monster"].Num("chanceToEquipMisc1") == 20 &&
                changes["monster"].Num("chanceToEquipMisc1Item1") == 25, "Keep monster slot chance unchanged");
        Require(Ratio(inner) == 1 && Ratio(outer) == 1, "Rebuilds must use the original weights");

        var mixed = Add("mixed", "LootMasterTable");
        Entry(mixed, 1, "common", 8000);
        Entry(mixed, 2, "epic", 1000);
        Entry(mixed, 3, "recipe", 1000);
        var combined = Settings.FromPairs(recipes.ToPairs());
        combined.EpicMultiplier = 2;
        combined.BlueprintMultiplier = 1;
        var gearOnly = Transforms.BuildRecords(db, combined, _ => { }).Records["mixed"];
        combined.BlueprintMultiplier = 5;
        var both = Transforms.BuildRecords(db, combined, _ => { }).Records["mixed"];
        Require(Math.Abs(Ratio(both) - Ratio(gearOnly)) < 0.01, "Preserve the adjusted common to Epic ratio");
        double RecipeOdds(Record r) => r.Num("lootWeight3") / (r.Num("lootWeight1") + r.Num("lootWeight2"));
        Require(Math.Abs(RecipeOdds(both) / RecipeOdds(gearOnly) - 5) < 0.01, "Stack recipe odds with gear settings");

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
        var chest = Reward("chest", "2");
        chest.SetStr("loot1Name1", "recipe");
        chest.SetStr("loot2Name1", "material");
        recipes.BlueprintMultiplier = 3;
        foreach (int rate in new[] { 1, 2 })
        {
            recipes.DropAmountMultiplier = rate;
            var reward = Transforms.BuildRecords(db, recipes, _ => { }).Records["chest"];
            var a = reward.AllNum("loot1Chance");
            var b = reward.AllNum("loot2Chance");
            Require(a.Count == 13 * rate && a[0] == 1000 && a[rate] == 0, "Keep guaranteed and disabled rolls");
            for (int i = 0; i < a.Count; i++)
                Require(Math.Abs(a[i] + b[i] - 1000) < 1e-6, "Keep each roll's total weight");
            for (int i = 2 * rate; i < 3 * rate; i++)
                Require(a[i] == 500 && b[i] == 500, "Apply the recipe boost before repeating chest rolls");
        }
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

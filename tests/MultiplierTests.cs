using System;
using System.IO;
using System.Linq;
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
        void CheckLargeWeights(Record table)
        {
            double rarePair = table.Num("rareBothPrefixSuffix"), magicPair = table.Num("bothPrefixSuffix");
            Require(magicPair > 0 && rarePair + magicPair <= int.MaxValue && rarePair / magicPair == 4_900_000,
                    "Keep double rare odds intact when the unscaled weight exceeds Int32");
        }
        CheckLargeWeights(result);

        var affixes = Add("affixes", "LootItemTable_DynWeight");
        foreach (var key in new[] { "prefixOnly", "suffixOnly", "rarePrefixOnly", "rareSuffixOnly", "bothPrefixSuffix",
                                    "normalPrefixRareSuffix", "rarePrefixNormalSuffix", "rareBothPrefixSuffix",
                                    "brokenOnly", "noPrefixNoSuffix" })
            affixes.SetNums(key, new[] { 10.0 }, FieldType.Int);
        var rolls = Transforms.BuildRecords(db, new Settings {
            RareAffixMultiplier = 3, DoubleAffixMultiplier = 2, PlainItemMultiplier = 0
        }, _ => { }).Records["affixes"];
        Require(rolls.Num("prefixOnly") == 10 && rolls.Num("suffixOnly") == 10 &&
                rolls.Num("rarePrefixOnly") == 30 && rolls.Num("rareSuffixOnly") == 30,
                "Only rare single affixes get the rare multiplier");
        Require(rolls.Num("bothPrefixSuffix") == 20 && rolls.Num("normalPrefixRareSuffix") == 60 &&
                rolls.Num("rarePrefixNormalSuffix") == 60 && rolls.Num("rareBothPrefixSuffix") == 180,
                "Apply the pair multiplier once and the rare multiplier once per rare affix");
        Require(rolls.Num("brokenOnly") == 0 && rolls.Num("noPrefixNoSuffix") == 0,
                "Plain outcomes should still be removable");

        var necklace = Add("necklace", "LootItemTable_DynWeight");
        necklace.SetNums("normalPrefixRareSuffix", new[] { 475.0 }, FieldType.Int);
        necklace.SetNums("rarePrefixNormalSuffix", new[] { 475.0 }, FieldType.Int);
        necklace.SetNums("rareBothPrefixSuffix", new[] { 50.0 }, FieldType.Int);
        necklace.SetNums("bothPrefixSuffix", new[] { 0.0 }, FieldType.Int);
        var pairs = Transforms.BuildRecords(db, settings, _ => { }).Records["necklace"];
        Require(pairs.Num("normalPrefixRareSuffix") == 4_750_000 && pairs.Num("rarePrefixNormalSuffix") == 4_750_000 &&
                pairs.Num("rareBothPrefixSuffix") == 50_000_000 && pairs.Num("bothPrefixSuffix") == 0,
                "Double rares should gain an extra factor of 100 over mixed pairs at maximum settings");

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
        var gear = Settings.FromPairs(Settings.Presets[0].Value);
        gear.EpicMultiplier = 10;
        var fivePercent = Reward("fivePercent", "4");
        fivePercent.SetNums("loot1Chance", new double[] { 50, 0, 1000, 25 }, FieldType.Float);
        fivePercent.SetNums("loot2Chance", new double[] { 950, 1000, 0, 475 }, FieldType.Float);
        fivePercent.SetNums("loot3Chance", new double[] { 0, 0, 0, 500 }, FieldType.Float);
        fivePercent.SetStr("loot3Name1", "material");
        fivePercent.SetNums("loot3Weight1", new[] { 1.0 }, FieldType.Int);
        var boosted = Transforms.BuildRecords(db, gear, _ => { }).Records["fivePercent"];
        Require(boosted.AllNum("loot1Chance").SequenceEqual(new double[] { 500, 0, 1000, 250 }),
                "10x should raise a 5% Epic set to 50% without enabling disabled or changing guaranteed rolls");
        Require(boosted.AllNum("loot2Chance")[3] == 250 && boosted.AllNum("loot3Chance")[3] == 500,
                "Take the extra chance from ordinary gear only");

        // A mixed 5% group contains 4% Epic and 1% Legendary across the entire roll.
        // At Epic 10x it should own 41% of the roll, with the split adjusted inside.
        var pool = Reward("pool", "1");
        pool.SetNums("loot1Chance", new[] { 50.0 }, FieldType.Float);
        pool.SetNums("loot2Chance", new[] { 950.0 }, FieldType.Float);
        pool.SetNums("loot1Weight1", new[] { 400.0 }, FieldType.Int);
        pool.SetStr("loot1Name2", "legendary");
        pool.SetNums("loot1Weight2", new[] { 100.0 }, FieldType.Int);
        var expanded = Transforms.BuildRecords(db, gear, _ => { }).Records["pool"];
        double poolEpic = expanded.Num("loot1Weight1") / (expanded.Num("loot1Weight1") + expanded.Num("loot1Weight2"));
        Require(Math.Abs(expanded.Num("loot1Chance") - 410) < 1e-6 &&
                Math.Abs(poolEpic * expanded.Num("loot1Chance") - 400) < 0.1,
                "Change both the group chance and its internal Epic share");

        var tiers = Reward("tiers", "1");
        foreach (var (index, name, weight) in new[] { (1, "epic", 10), (2, "legendary", 20),
                                                     (3, "rare", 30), (4, "common", 940) })
        {
            tiers.SetNums($"loot{index}Chance", new[] { (double)weight }, FieldType.Float);
            tiers.SetStr($"loot{index}Name1", name);
            tiers.SetNums($"loot{index}Weight1", new[] { 1.0 }, FieldType.Int);
        }
        gear.LegendaryMultiplier = 3;
        gear.MiMultiplier = 4;
        gear.DropAmountMultiplier = 2;
        var spread = Transforms.BuildRecords(db, gear, _ => { }).Records["tiers"];
        Require(spread.AllNum("loot1Chance")[1] == 100 && spread.AllNum("loot2Chance")[1] == 60 &&
                spread.AllNum("loot3Chance")[1] == 120 && spread.AllNum("loot4Chance")[1] == 720,
                "Apply Epic, Legendary and MI multipliers before repeating rolls");
        gear.EpicMultiplier = gear.LegendaryMultiplier = 50;
        var capped = Transforms.BuildRecords(db, gear, _ => { }).Records["tiers"];
        Require(Math.Abs(capped.Num("loot1Chance") - 1000.0 / 3) < 1e-6 &&
                Math.Abs(capped.Num("loot2Chance") - 2000.0 / 3) < 1e-6 &&
                capped.Num("loot3Chance") == 0 && capped.Num("loot4Chance") == 0,
                "When full, split the gear budget between Epic and Legendary sets proportionally");

        var nested = Reward("nested", "3");
        var sub = Add("sub", "LootMasterTable");
        Entry(sub, 1, "epic", 100);
        Entry(sub, 2, "common", 900);
        nested.SetStr("loot1Name1", "sub");
        gear = Settings.FromPairs(Settings.Presets[0].Value);
        gear.EpicMultiplier = 2;
        var nestedChanges = Transforms.BuildRecords(db, gear, _ => { }).Records;
        var subResult = nestedChanges["sub"];
        var parent = nestedChanges.TryGetValue("nested", out var changedParent) ? changedParent : nested;
        double epicChance = parent.AllNum("loot1Chance")[3] / 1000 * Ratio(subResult) / (1 + Ratio(subResult));
        Require(Math.Abs(epicChance - 0.10) < 0.001, "Already adjusted sub-tables must not be boosted twice");

        // A special reward can look like ordinary gear below its unlock level.
        var fallback = Add("fallback", "LevelTable");
        fallback.SetNums("levels", new[] { 1.0, 50.0 }, FieldType.Int);
        fallback.SetStrs("records", new[] { "common", "legendary" });
        var protectedRoll = Reward("protected", "3");
        protectedRoll.SetStr("loot2Name1", "fallback");
        Require(!Transforms.BuildRecords(db, gear, _ => { }).Records.ContainsKey("protected"),
                "An early fallback must not take weight from a later special reward");
        var gated = Add("gated", "LevelTable");
        gated.SetNums("levels", new[] { 50.0 }, FieldType.Int);
        gated.SetStr("records", "epic");
        var late = Reward("late", "3");
        late.SetStr("loot1Name1", "gated");
        var limited = Transforms.BuildRecords(db, gear, _ => { }).Records["late"];
        Require(limited.AllNum("loot1Chance")[3] > 500 && limited.AllNum("loot2Chance")[3] > 0,
                "Keep a viable ordinary group below the Epic unlock level");

        var withRecipe = Reward("withrecipe", "3");
        withRecipe.SetStr("loot1Name2", "recipe");
        withRecipe.SetNums("loot1Weight2", new[] { 10.0 }, FieldType.Int);
        withRecipe.SetStr("loot3Name1", "material");
        withRecipe.SetNums("loot3Weight1", new[] { 10.0 }, FieldType.Int);
        withRecipe.SetNums("loot3Chance", new double[] { 0, 0, 500 }, FieldType.Float);
        gear.BlueprintMultiplier = 3;
        gear.EpicMultiplier = 1;
        var recipeOnly = Transforms.BuildRecords(db, gear, _ => { }).Records["withrecipe"];
        gear.EpicMultiplier = 2;
        var together = Transforms.BuildRecords(db, gear, _ => { }).Records["withrecipe"];
        Require(together.AllNum("loot1Chance")[2] > recipeOnly.AllNum("loot1Chance")[2] &&
                Math.Abs(together.AllNum("loot3Chance")[2] - recipeOnly.AllNum("loot3Chance")[2]) < 1e-6,
                "Exchanging gear sets must preserve separate materials even with boosted recipes");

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
            var affixPath = Path.Combine(temp.FullName, "affixes.arz");
            Arz.Write(affixPath, new[] { result });
            var savedAffixes = new Db();
            Arz.Read(affixPath, null, savedAffixes);
            CheckLargeWeights(savedAffixes.Get("full"));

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

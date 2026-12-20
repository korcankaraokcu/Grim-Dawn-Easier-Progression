# Grim Dawn – Easier Progression

A settings UI that builds a personal Grim Dawn mod (`mods/EasierProgression`) with adjustable:

| Setting | What it changes in the game database |
|---|---|
| **Monster XP** | Wraps the four kill-XP equations in `records/game/experienceformulas.dbr` with `(...)*x`. Level curve, skill/attribute/devotion points are untouched. |
| **Friendly rep per kill** | Scales `killBonus*` on faction controllers (e.g. killing beasts → Devil's Crossing / Coven). |
| **Hostile rep per kill** | Scales `killPenalty*` (how fast enemies hate you → Nemesis spawns). |
| **Remove diminishing rep** | Sets `common/championMonsterGainReduction` to 1.0. |
| **Legendary / Epic / MI chance** | Reweights gear drops without changing the number of rolls. In chests, Shattered Realm rewards, Monster Totems and Devotion Shrines, the builder adjusts both the chance of selecting a loot group and the items within it. Only groups that offer ordinary gear across levels can give up their share to other groups. Dedicated material rolls stay intact. Epic and Legendary items get priority over Monster Infrequents (MIs). When the targets exceed the available gear drops, the builder scales Epic and Legendary targets down proportionally. Actual gains vary by level and loot table. |
| **Blueprints / Recipes** | Multiplies the weight of crafting recipes relative to other items in the same roll, after gear rarity adjustments. |
| **Drop rate** | Multiplies each monster loot slot's drop chance (`chanceToEquip*`, capped at 100%). A slot still drops at most one item per kill. Guaranteed and cosmetic-only slots stay unchanged. For chests (including Shattered Realm rewards), breakables, Monster Totems and Devotion Shrines, the builder multiplies the roll count and repeats each roll's loot weights (`loot1Chance`, `loot2Chance`, etc.). Rolls can yield gear, materials or other rewards. Devotion points stay unchanged. |
| **Gold amount** | Wraps the gold formulas in the 18 shared gold-generator records with `(...)*x` and scales their min/max clamps to match. |
| **Free inventory bags** | Kerrick, the Devil's Crossing merchant, has 5 Inventory Bags for 0 gold from the start, restocked whenever his stock rerolls: his unused Potion stock category (`merchanttbl_a01`) is pointed at the bag with a count of 5. The Devil's Crossing faction vendor also always stocks them once you're Friendly (`marketStaticItems` on `devilscrossing_friendly_01`). |
| **Rare affixes / prefix+suffix / plain items** | The rare multiplier applies once per rare affix, twice for double rares. Prefix + Suffix applies once to any pair. Plain items have a separate weight. |
| **Stat rolls (min/max %)** | Moves each affix's roll range inside its vanilla range (see below). |

## Use

1. Run `GrimDawnEasierProgression.exe`. It needs nothing installed: it runs on .NET Framework 4.8,
   which ships with Windows 10 and 11.
2. Pick a preset or move the sliders, then click **Build / Update mod** (~8 s).
3. In Grim Dawn: **Play → Custom Game → EasierProgression**. Create a new character or bring one in.
4. Rebuild after every game patch so the mod always copies current game data.

Settings are saved in `settings.json` next to the exe. Headless rebuild with them:
`GrimDawnEasierProgression.exe --build` (optionally `--settings other.json`).

## Building from source

Needs the .NET SDK (8 or newer; `winget install Microsoft.DotNet.SDK.8`):

```
dotnet build src -c Release
```

The exe is written to `src/bin/Release/net48/`.

Run `dotnet run --project tests -c Release` to check multiplier validation and loot weights
with synthetic records. These tests need the .NET 8 SDK and run without a Grim Dawn installation.

## How the stat-roll setting works

Every affix record has `lootRandomizerJitter` = J (0–50). A stat with base value V rolls in
`V·(1−J%) … V·(1+J%)`. For a new minimum at *a*% and a new maximum at *b*% of that range, the
builder scales the affix's stat fields by `s = 1 + J·(a+b−1)` and sets the jitter to
`J' = J·(b−a)/s`, so the new range is exactly `[min + a·(max−min), min + b·(max−min)]`.

Example: Min 50 %, Max 100 % turns `+16–24% Physical Damage` into `+20–24%`.

Applies to magic/rare prefixes and suffixes, MI affixes, blacksmith crafting bonuses and Ascended
affixes. Items' own base stats are not affected and still roll as in vanilla (e.g. a Monster Infrequent's
physical damage %): the item templates have no jitter field, so raising their values would also push
the best rolls above the vanilla maximum.
Proc chances, durations, conversions and skill bonuses are not scaled.

## Notes

- Kerrick's stock is rolled per category (a loot table plus a min/max count). The bag gets his
  unused Potion category with a count of 5, so they're always there and he loses no regular stock.
  Vanilla uses the same trick to sell a quest item (Benevald's Chest category). The faction vendor
  (fixed, always-in-stock list) is a second source.
- Quest items may drop more than once with a higher Drop rate. This is left as-is on purpose: it helps
  when farming for items and doesn't cause issues with quests.
- The bags are not handed out through a quest. That is possible (GDModdingTool's optional mod makes
  the first quest give all five), but quests are compiled binary files in `resources/Quests.arc`
  with an undocumented format, edited only with Crate's QuestEditor/Asset Manager. The mod would
  have to ship a hand-edited copy of the whole quest, which a game patch could silently undo or
  break. This builder only writes database records, copied fresh from the game on every build.
- Each mod has its own saves, separate from vanilla. Back up `Documents\My Games\Grim Dawn\save` first.
- Items only store their affix references and a seed, so changing the roll settings also re-evaluates
  items you already own in this mod.
- Bounty and quest reputation and quest XP live in quest files, not the database, so they're unchanged.
- The ±J reading of the jitter value is inferred from the data and templates, not from Crate docs.
  It was checked in game with Min 100 / Max 100: affixes rolled at the top of their vanilla range.

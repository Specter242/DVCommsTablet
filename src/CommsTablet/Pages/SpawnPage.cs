using System.Collections.Generic;
using System.Linq;
using CommsTablet.Core;
using CommsTablet.Tablet;
using DV;
using DV.Localization;
using DV.ThingTypes;
using UnityEngine;

namespace CommsTablet.Pages
{
 internal sealed class SpawnPage : TabletPage
    {
        private const int Locos = 0, Cars = 1, Recent = 2;
        private static readonly string[] SectionNames = { "LOCOS", "CARS", "RECENT" };

        internal const string RecentKey = "CommsTablet_SpawnRecent";
        private const int RecentMost = 9;

        private readonly struct Entry
        {
            internal readonly TrainCarType_v2 Type;
            internal readonly TrainCarLivery Livery;

            internal Entry(TrainCarType_v2 type, TrainCarLivery livery)
            {
                Type = type;
                Livery = livery;
            }
        }

        // Each tile's livery or car type identity, instead of live spawner indices.
        private readonly List<Entry> entries = new List<Entry>();
        private TrainCarType_v2 openType;
        private (int category, TrainCarType_v2 type, TrainCarLivery livery)? remembered;
        // What the list left out on its last refresh, each "name (why)".
        private readonly List<string> locked = new List<string>();

        private readonly RecentList recent = new RecentList(RecentMost);

        /// <summary>The save's own data; none on a multiplayer guest, whose list lasts for the session.</summary>
        private static SaveGameData Saved
        {
            get
            {
                var saves = Session.IsMultiplayerClient ? null : DV.Utils.SingletonBehaviour<SaveGameManager>.Instance;
                return saves != null ? saves.data : null;
            }
        }

        private void ReadRecent()
        {
            // From the save each time: another tablet may have added to it.
            var saved = Saved;
            if (saved != null)
                recent.Read(saved.GetString(RecentKey));
        }

        private void KeepRecent(TrainCarLivery livery)
        {
            ReadRecent();
            recent.Add(livery.id);
            Saved?.SetString(RecentKey, recent.Written());
        }

        internal override string EmptyText => Section == Recent ? "The locos and cars you choose show here." : base.EmptyText;

        internal SpawnPage(TabletRadio radio) : base(radio) { }

        internal override string Name => "SPAWN";


        internal override ICommsRadioMode Mode => Radio.Spawner;

        internal override bool Available => Radio.Spawner != null && GameMembers.SpawnResolves
            && Session.CheatMode && Radios.Allow(r => r.carSpawnerControl);

        internal override string[] Sections => SectionNames;

        internal override string Hint => locked.Count == 0 ? null
            : locked.Count == 1 ? "Locked: " + locked[0]
            : $"Locked: {locked[0]} and {locked.Count - 1} more";

        /// <summary>Why the spawner leaves a livery out: the license it needs, else its garage (the game's IsCarLiveryUnlocked, in its order).</summary>
        private static string WhyLocked(TrainCarLivery livery)
        {
            try
            {
                var licenses = DV.Utils.SingletonBehaviour<LicenseManager>.Instance;
                if (livery.requiredLicense != null && licenses != null && !licenses.IsGeneralLicenseAcquired(livery.requiredLicense))
                    return "needs its license";
            }
            catch (System.Exception)
            {
                // Read as a garage below.
            }
            return "garage locked";
        }

        private void Locked(string name, TrainCarLivery livery) => locked.Add($"{name} ({WhyLocked(livery)})");

        internal override void SelectSection(int section)
        {
            base.SelectSection(section);
            openType = null;
        }

        internal override int Selected
        {
            get
            {
                var spawner = Radio.Spawner;
                if (spawner == null || !GameMembers.SpawnResolves)
                    return -1;
                var state = GameMembers.GetSpawnState(spawner);
                if (Section == Recent)
                {
                    var aiming = state == GameMembers.SpawnPickLoco || state == GameMembers.SpawnPickCarLivery || state == GameMembers.SpawnPickDestination ? LiveryAt(spawner) : null;
                    return aiming == null ? -1 : entries.FindIndex(e => e.Livery == aiming);
                }
                if (state == GameMembers.SpawnPickLoco || (state == GameMembers.SpawnPickDestination && CategoryOf(spawner) == GameMembers.SpawnLoco))
                {
                    if (Section != Locos)
                        return -1;
                    var locos = GameMembers.SpawnLocos(spawner);
                    var index = GameMembers.SpawnLocoIndex(spawner);
                    var current = locos != null && index >= 0 && index < locos.Count ? locos[index] : null;
                    return current == null ? -1 : entries.FindIndex(e => e.Livery == current);
                }
                if (state != GameMembers.SpawnPickCarLivery && state != GameMembers.SpawnPickDestination || Section != Cars)
                    return -1;
                var type = TypeAt(spawner, GameMembers.SpawnCarTypeIndex(spawner));
                if (openType == null)
                    return type == null ? -1 : entries.FindIndex(e => e.Type == type);
                if (type != openType || type == null)
                    return -1;
                var map = GameMembers.SpawnCarLiveries(spawner);
                if (map == null || !map.TryGetValue(type, out var liveries) || liveries == null)
                    return -1;
                var liveryIndex = GameMembers.SpawnCarLiveryIndex(spawner);
                var currentLivery = liveryIndex >= 0 && liveryIndex < liveries.Count ? liveries[liveryIndex] : null;
                return currentLivery == null ? -1 : entries.FindIndex(e => e.Livery == currentLivery);
            }
        }

        /// <summary>The livery the spawner stands at, in the category it is in.</summary>
        private static TrainCarLivery LiveryAt(CommsRadioCarSpawner spawner)
        {
            if (CategoryOf(spawner) == GameMembers.SpawnLoco)
            {
                var locos = GameMembers.SpawnLocos(spawner);
                var at = GameMembers.SpawnLocoIndex(spawner);
                return locos != null && at >= 0 && at < locos.Count ? locos[at] : null;
            }
            var type = TypeAt(spawner, GameMembers.SpawnCarTypeIndex(spawner));
            var map = GameMembers.SpawnCarLiveries(spawner);
            var index = GameMembers.SpawnCarLiveryIndex(spawner);
            return type != null && map != null && map.TryGetValue(type, out var liveries) && liveries != null && index >= 0 && index < liveries.Count ? liveries[index] : null;
        }

        private static int CategoryOf(CommsRadioCarSpawner spawner) => System.Convert.ToInt32(GameMembers.SpawnCategory.GetValue(spawner));

        private static TrainCarType_v2 TypeAt(CommsRadioCarSpawner spawner, int index)
        {
            var types = GameMembers.SpawnCarTypes(spawner);
            return types != null && index >= 0 && index < types.Count ? types[index] : null;
        }

        private static string LiveryName(TrainCarLivery livery) => livery != null ? LocalizationAPI.L(livery.localizationKey) : "?";

        internal override void Refresh()
        {
            tiles.Clear();
            entries.Clear();
            locked.Clear();
            var spawner = Radio.Spawner;
            if (spawner == null || !GameMembers.SpawnResolves)
                return;
            if (Section == Locos)
            {
                var locos = GameMembers.SpawnLocos(spawner);
                if (locos == null)
                    return;
                for (var i = 0; i < locos.Count; i++)
                {
                    if (locos[i] == null)
                        continue;
                    if (GameMembers.SpawnLiveryUnlocked(locos[i]))
                        Add(new Entry(null, locos[i]), new Tile(LiveryName(locos[i]), locos[i].icon, locos[i]));
                    else
                        Locked(LiveryName(locos[i]), locos[i]);
                }
                return;
            }
            if (Section == Recent)
            {
                ReadRecent();
                var known = GameMembers.SpawnLocos(spawner);
                var cars = GameMembers.SpawnCarLiveries(spawner);
                foreach (var id in recent.Ids)
                {
                    // A null type is a loco's, as in LOCOS.
                    var loco = known?.FirstOrDefault(l => l != null && l.id == id);
                    if (loco != null)
                    {
                        if (GameMembers.SpawnLiveryUnlocked(loco))
                            Add(new Entry(null, loco), new Tile(LiveryName(loco), loco.icon, loco));
                        continue;
                    }
                    var type = cars?.Keys.FirstOrDefault(t => t != null && cars[t] != null && cars[t].Any(l => l != null && l.id == id));
                    var livery = type != null ? Unlocked(spawner, type).FirstOrDefault(l => l.id == id) : null;
                    if (livery != null)
                        Add(new Entry(type, livery), new Tile(LiveryName(livery), livery.icon, livery));
                }
                return;
            }
            var types = GameMembers.SpawnCarTypes(spawner);
            if (openType == null)
            {
                if (types == null)
                    return;
                for (var i = 0; i < types.Count; i++)
                {
                    var type = types[i];
                    if (type == null)
                        continue;
                    if (!GameMembers.SpawnCarTypeUnlocked(type))
                    {
                        var sample = type.liveries?.FirstOrDefault(l => l != null);
                        if (sample != null)
                            Locked(LocalizationAPI.L(type.localizationKey), sample);
                        continue;
                    }
                    var first = Unlocked(spawner, type).FirstOrDefault();
                    Add(new Entry(type, null), new Tile(LocalizationAPI.L(type.localizationKey), first != null ? first.icon : null, first));
                }
                return;
            }
            Add(default, new Tile("BACK", null, back: true));
            foreach (var livery in Unlocked(spawner, openType))
                Add(new Entry(openType, livery), new Tile(LiveryName(livery), livery.icon, livery));
            var map = GameMembers.SpawnCarLiveries(spawner);
            if (map != null && map.TryGetValue(openType, out var all) && all != null)
                foreach (var livery in all)
                    if (livery != null && !GameMembers.SpawnLiveryUnlocked(livery))
                        Locked(LiveryName(livery), livery);
        }

        private void Add(Entry entry, Tile tile)
        {
            entries.Add(entry);
            tiles.Add(tile);
        }

        /// <summary>A car type's unlocked liveries.</summary>
        private static IEnumerable<TrainCarLivery> Unlocked(CommsRadioCarSpawner spawner, TrainCarType_v2 type)
        {
            var map = GameMembers.SpawnCarLiveries(spawner);
            if (type == null || map == null || !map.TryGetValue(type, out var liveries) || liveries == null)
                yield break;
            for (var i = 0; i < liveries.Count; i++)
                if (liveries[i] != null && GameMembers.SpawnLiveryUnlocked(liveries[i]))
                    yield return liveries[i];
        }

        internal override void Press(int tile)
        {
            var spawner = Radio.Spawner;
            if (tile < 0 || tile >= entries.Count || spawner == null || !GameMembers.SpawnResolves)
                return;
            Notice = null;
            if (Section != Cars)
            {
                var livery = entries[tile].Livery;
                if (livery != null)
                    Choose(entries[tile].Type == null ? GameMembers.SpawnLoco : GameMembers.SpawnCar, entries[tile].Type, livery);
                return;
            }
            if (openType == null)
            {
                var type = entries[tile].Type;
                if (type == null)
                    return;
                var liveries = Unlocked(spawner, type).ToList();
                if (liveries.Count == 1)
                {
                    Choose(GameMembers.SpawnCar, type, liveries[0]);
                    return;
                }
                openType = type;
                Scroll = 0;
                Refresh();
                return;
            }
            if (tiles[tile].Back)
            {
                openType = null;
                Scroll = 0;
                Refresh();
                return;
            }
            var chosen = entries[tile].Livery;
            if (chosen != null)
                Choose(GameMembers.SpawnCar, openType, chosen);
        }

        private void Choose(int category, TrainCarType_v2 type, TrainCarLivery livery)
        {
            remembered = (category, type, livery);
            KeepRecent(livery);
            var spawner = Radio.Spawner;
            Radio.Drive(this, spawner.confirmSound, () =>
            {
                // Indexes resolved afresh in the spawner's lists, which the tablet does not own.
                if (category == GameMembers.SpawnLoco)
                {
                    var locos = GameMembers.SpawnLocos(spawner);
                    var index = locos != null ? locos.IndexOf(livery) : -1;
                    if (index < 0)
                        return false;
                    GameMembers.SetSpawnCategory(spawner, GameMembers.SpawnLoco);
                    spawner.OnUse();                                  // → PickCategory
                    GameMembers.SpawnLocoIndex(spawner) = index;
                    spawner.OnUse();                                  // → PickLoco
                    return GameMembers.GetSpawnState(spawner) == GameMembers.SpawnPickLoco && GameMembers.SpawnLocoIndex(spawner) == index;
                }
                var types = GameMembers.SpawnCarTypes(spawner);
                var map = GameMembers.SpawnCarLiveries(spawner);
                var typeIndex = type != null && types != null ? types.IndexOf(type) : -1;
                if (typeIndex < 0 || map == null || !map.TryGetValue(type, out var liveries) || liveries == null)
                    return false;
                var liveryIndex = liveries.IndexOf(livery);
                if (liveryIndex < 0)
                    return false;
                GameMembers.SetSpawnCategory(spawner, GameMembers.SpawnCar);
                spawner.OnUse();                                      // → PickCategory
                GameMembers.SpawnCarTypeIndex(spawner) = typeIndex;
                spawner.OnUse();                                      // → PickCarType
                GameMembers.SpawnCarLiveryIndex(spawner) = liveryIndex;
                spawner.OnUse();                                      // → PickCarLivery, or PickDestination for a type with one livery
                var state = GameMembers.GetSpawnState(spawner);
                return (state == GameMembers.SpawnPickCarLivery || state == GameMembers.SpawnPickDestination)
                       && GameMembers.SpawnCarTypeIndex(spawner) == typeIndex && GameMembers.SpawnCarLiveryIndex(spawner) == liveryIndex;
            });
        }

        internal override void Capture()
        {
            var spawner = Radio.Spawner;
            if (spawner == null || !GameMembers.SpawnResolves)
                return;
            var state = GameMembers.GetSpawnState(spawner);
            if (state != GameMembers.SpawnPickLoco && state != GameMembers.SpawnPickCarLivery && state != GameMembers.SpawnPickDestination)
            {
                remembered = null;
                return;
            }
            if (CategoryOf(spawner) == GameMembers.SpawnLoco)
            {
                var locos = GameMembers.SpawnLocos(spawner);
                var index = GameMembers.SpawnLocoIndex(spawner);
                remembered = locos != null && index >= 0 && index < locos.Count ? (GameMembers.SpawnLoco, null, locos[index]) : ((int, TrainCarType_v2, TrainCarLivery)?)null;
                return;
            }
            var type = TypeAt(spawner, GameMembers.SpawnCarTypeIndex(spawner));
            var liveryIndex = GameMembers.SpawnCarLiveryIndex(spawner);
            var map = GameMembers.SpawnCarLiveries(spawner);
            remembered = type != null && map != null && map.TryGetValue(type, out var liveries) && liveries != null && liveryIndex >= 0 && liveryIndex < liveries.Count
                ? (GameMembers.SpawnCar, type, liveries[liveryIndex]) : ((int, TrainCarType_v2, TrainCarLivery)?)null;
        }

        internal override void Reapply()
        {
            if (remembered.HasValue)
                Choose(remembered.Value.category, remembered.Value.type, remembered.Value.livery);
        }
    }
}

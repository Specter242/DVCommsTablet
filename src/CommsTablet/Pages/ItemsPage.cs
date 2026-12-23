using System;
using System.Collections.Generic;
using System.Linq;
using CommsTablet.Tablet;
using DV;
using DV.CabControls;
using DV.Customization.Gadgets;
using DV.Utils;
using UnityEngine;

namespace CommsTablet.Pages
{
 internal sealed class ItemsPage : TabletPage
    {
        /// <summary>
        /// Items that are paperwork filled in from a job, debt or fee (spawned
        /// bare they hold nothing, or fail), by component and by prefab, and
        /// the game's unused ones (untranslated).
        /// </summary>
        private static readonly string[] DataBound =
        {
            "JobBooklet", "JobOverview", "JobReport", "JobExpiredReport", "JobMissingLicenseReport", "FeesReport",
        };

        private static readonly string[] Left =
        {
            "JobOverview", "DebtWarningReport", "TutorialWarningReport", "CoalLump1", "CoalLump2", "CoalLump3", "Label", "TutorialSummary",
        };

        private const int General = 0, Gadgets = 1, Licenses = 2;
        private static readonly string[] SectionNames = { "ITEMS", "GADGETS", "LICENSES" };

        /// <summary>How far ahead of the eyes an item appears, past the held tablet.</summary>
        private const float Ahead = 0.7f;

        private readonly List<InventoryItemSpec> specs = new List<InventoryItemSpec>();
        private InventoryItemSpec queued;

        internal ItemsPage(TabletRadio radio) : base(radio) { }

        internal override string Name => "ITEMS";

        internal override ICommsRadioMode Mode => null;

        internal override bool Available => Session.CheatMode && !Session.IsMultiplayerClient && Globals.G?.Items?.items != null;

        internal override bool CanUse => Session.CheatMode && !Session.IsMultiplayerClientFresh && Globals.G?.Items?.items != null;

        internal override int Selected => -1;

        internal override string[] Sections => SectionNames;

        internal override string EmptyText => "No items to spawn.";

        internal override string Hint => "Each press drops one in front of you";

        internal override string Status => "Choose an item to spawn";

        /// <summary>The items offered, in tile order, for the self-test.</summary>
        internal IReadOnlyList<InventoryItemSpec> Specs => specs;

        internal override void Refresh()
        {
            tiles.Clear();
            specs.Clear();
            var all = Globals.G?.Items?.items;
            if (all == null)
                return;
            var seen = new HashSet<string>();
            foreach (var spec in all
                .Where(s => s != null && Offered(s) && SectionOf(s) == Section && seen.Add(s.ItemPrefabName))
                .OrderBy(s => SortKey(NameOf(s)), StringComparer.OrdinalIgnoreCase))
            {
                specs.Add(spec);
                tiles.Add(new Tile(NameOf(spec), spec.ItemIconSprite));
            }
        }

        /// <summary>Licenses by their prefab; gadgets (mounted in a cab) by the game's gadget component; the rest.</summary>
        internal static int SectionOf(InventoryItemSpec spec) =>
            spec.ItemPrefabName.StartsWith("License", StringComparison.Ordinal) ? Licenses
            : spec.GetComponent<GadgetItem>() != null ? Gadgets : General;

        private static bool Offered(InventoryItemSpec spec)
        {
            if (string.IsNullOrEmpty(spec.ItemPrefabName) || spec.ItemPrefabName == TabletItem.PrefabName
                || Guests.GuestRegistry.Retires(spec.ItemPrefabName) || Array.IndexOf(Left, spec.ItemPrefabName) >= 0)
                return false;
            foreach (var component in spec.GetComponents<Component>())
                if (component != null && Array.IndexOf(DataBound, component.GetType().Name) >= 0)
                    return false;
            return true;
        }

        /// <summary>Numbers in a name compared as numbers: Cassette A2 before Cassette A10.</summary>
        private static string SortKey(string name) =>
            System.Text.RegularExpressions.Regex.Replace(name, @"\d+", m => m.Value.PadLeft(6, '0'));

        private static string NameOf(InventoryItemSpec spec)
        {
            string name = null;
            try { name = spec.LocalizedName; }
            catch (Exception) { }
            return string.IsNullOrEmpty(name) || name.StartsWith("<", StringComparison.Ordinal) ? spec.ItemPrefabName : name;
        }

        // The press comes in the canvas pass; the item is made at the start of the next update (RunQueued).
        internal override void Press(int tile)
        {
            if (tile < 0 || tile >= specs.Count)
                return;
            queued = specs[tile];
        }

        internal override bool RunQueued()
        {
            if (queued == null)
                return false;
            var spec = queued;
            queued = null;
            Notice = Spawn(spec, out var made) ? $"{NameOf(spec)} spawned" : $"{NameOf(spec)}: could not spawn";
            if (made != null)
                Main.Mod?.Logger.Log($"Items app: spawned {spec.ItemPrefabName}");
            return true;
        }

        /// <summary>Makes one <paramref name="spec"/> in front of the player's eyes, as the game's console does.</summary>
        internal bool Spawn(InventoryItemSpec spec, out ItemBase made)
        {
            made = null;
            if (!CanUse)
                return false;
            var eyes = PlayerManager.ActiveCamera != null ? PlayerManager.ActiveCamera.transform : null;
            var storage = SingletonBehaviour<StorageController>.Instance;
            if (eyes == null || storage == null)
                return false;
            try
            {
                var item = UnityEngine.Object.Instantiate(spec, eyes.position + eyes.forward * Ahead, eyes.rotation);
                item.BelongsToPlayer = true;
                made = item.GetComponent<ItemBase>();
                if (made == null)
                {
                    UnityEngine.Object.Destroy(item.gameObject);
                    return false;
                }
                storage.AddItemToWorldStorage(made);
                return true;
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.LogException($"Spawning {spec.ItemPrefabName} failed", e);
                return false;
            }
        }

        internal override void SelectSection(int index)
        {
            base.SelectSection(index);
            queued = null;
        }

        internal override void Capture() { }

        internal override void Reapply() { }
    }
}

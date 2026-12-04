using System;
using System.Collections.Generic;
using System.Linq;
using DV.CashRegister;
using DV.Shops;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CommsTablet.Tablet
{
    /// <summary>
    /// Sells the tablet beside the comms radio, at its price and stock, or
    /// beside the clinometer where no shop stocks the radio. Realistic
    /// Firing's <c>FiringTabletShop</c> (d0f162e9).
    /// </summary>
    [HarmonyPatch(typeof(GlobalShopController), "Awake")]
    internal static class TabletShop
    {
        private static readonly string[] Neighbors = { TabletItem.RadioPrefab, "Clinometer" };

        private static InventoryItemSpec Spec => TabletItem.Template != null ? TabletItem.Template.GetComponent<InventoryItemSpec>() : null;

        private static void Prefix(GlobalShopController __instance)
        {
            try
            {
                var spec = Spec;
                if (spec == null || __instance.shopItemsData == null || __instance.shopItemsData.Any(d => d?.item == spec))
                    return;
                var source = Neighbors.Select(n => __instance.shopItemsData.FirstOrDefault(d => d?.item?.ItemPrefabName == n))
                    .FirstOrDefault(d => d != null);
                if (source == null)
                {
                    Main.Mod?.Logger.Warning("No comms radio or clinometer in the shops' items; the comms tablet is not sold");
                    return;
                }
                var data = new ShopItemData
                {
                    item = spec,
                    basePrice = source.basePrice,
                    isGlobal = source.isGlobal,
                    careerOnly = source.careerOnly,
                    soldOnlyAt = new List<Shop>(source.soldOnlyAt ?? new List<Shop>()),
                };
                var amount = AccessTools.Field(typeof(ShopItemData), "amount");
                amount.SetValue(data, amount.GetValue(source));
                __instance.shopItemsData.Add(data);
                Main.Mod?.Logger.Log($"Comms tablet in the shops' items beside the {source.item.ItemPrefabName}, at {source.basePrice:F0}");
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.LogException("Could not add the comms tablet to the shops' items", e);
            }
        }

        private static void Postfix(GlobalShopController __instance)
        {
            try
            {
                var spec = Spec;
                if (spec == null || __instance.globalShopList == null)
                    return;
                var count = 0;
                foreach (var shop in __instance.globalShopList)
                {
                    if (shop == null || shop.scanItemResourceModules == null || shop.scanItemResourceModules.Any(m => m?.sellingItemSpec == spec))
                        continue;
                    var source = Neighbors.Select(n => shop.scanItemResourceModules.FirstOrDefault(m => m?.sellingItemSpec?.ItemPrefabName == n))
                        .FirstOrDefault(m => m != null);
                    if (source == null)
                        continue;
                    var holder = new GameObject("[CommsTablet shelf template]");
                    holder.SetActive(false);
                    var copy = Object.Instantiate(source.gameObject, holder.transform, false);
                    copy.name = "CommsTablet_ShelfItem";
                    var tag = copy.GetComponent<ScanItemCashRegisterModule>();
                    tag.sellingItemSpec = spec;
                    ShowTablet(copy);
                    copy.transform.SetParent(source.transform.parent, false);
                    // Where the neighbor's tag starts; the shop's shelves then give each tag a space of its own (ShopShelves).
                    copy.transform.localPosition = source.transform.localPosition;
                    copy.transform.localRotation = source.transform.localRotation;
                    Object.Destroy(holder);
                    shop.scanItemResourceModules = shop.scanItemResourceModules.Append(tag).ToArray();
                    if (shop.cashRegister != null && shop.cashRegister.registerModules != null)
                    {
                        shop.cashRegister.registerModules = shop.cashRegister.registerModules.Append(tag).ToArray();
                        HearTag(shop.cashRegister, tag);
                    }
                    tag.ItemPurchased += __instance.AddItemToInstantiationQueue;
                    count++;
                }
                Main.Mod?.Logger.Log($"Comms tablet on the shelves of {count} shops");
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.LogException("Could not put the comms tablet on the shops' shelves", e);
            }
        }

        private static readonly AccessTools.FieldRef<ScanItemCashRegisterModule, TMPro.TextMeshPro> NameText =
            AccessTools.FieldRefAccess<ScanItemCashRegisterModule, TMPro.TextMeshPro>("itemNameText");
        private static readonly AccessTools.FieldRef<ScanItemCashRegisterModule, TMPro.TextMeshPro> PriceText =
            AccessTools.FieldRefAccess<ScanItemCashRegisterModule, TMPro.TextMeshPro>("itemPriceText");

        // The shelf copy at nine tenths, leaning back: inside the clinometers' space (0.376 m wide, 0.395 deep, 0.53 high).
        private const float ShelfScale = 0.9f, ShelfLean = 20f, ShelfFront = 0.08f;

        /// <summary>
        /// Leaves of the neighbor's tag its price plate (the branch with the
        /// name and price texts, the plate behind them, and the scanner's
        /// collider) and stands a tablet where its models were. The clinometer's
        /// tag holds nine models, each with a printed name of its own, a
        /// TextMeshPro text like the plate's (read in game, 2026-12-02).
        /// </summary>
        internal static void ShowTablet(GameObject shelfItem)
        {
            var root = shelfItem.transform;
            var tag = shelfItem.GetComponent<ScanItemCashRegisterModule>();
            var name = NameText(tag);
            var price = PriceText(tag);
            foreach (var child in root.Cast<Transform>().ToArray())
            {
                if (name != null && name.transform.IsChildOf(child) || price != null && price.transform.IsChildOf(child))
                    continue;
                Object.DestroyImmediate(child.gameObject);
            }
            var display = TabletBody.ShelfModel(root);
            // The tag's own z is out of the shelf and its y = 0 the shelf's top; the screen faces the model's -z.
            var lean = ShelfLean * Mathf.Deg2Rad;
            var height = TabletItem.Size.y * ShelfScale;
            display.localScale = Vector3.one * ShelfScale;
            display.localRotation = Quaternion.LookRotation(new Vector3(0f, -Mathf.Sin(lean), -Mathf.Cos(lean)), new Vector3(0f, Mathf.Cos(lean), -Mathf.Sin(lean)));
            display.localPosition = new Vector3(0f, height * 0.5f * Mathf.Cos(lean) + TabletItem.Thickness * 0.5f * Mathf.Sin(lean) * ShelfScale,
                -ShelfFront - height * 0.5f * Mathf.Sin(lean));
        }

        // A register hooks up its shelf tags once, when it comes on; one
        // already on would miss the tablet's. Realistic Firing's
        // FireIronShop.HearTag (a player's report, 2026-10-12).
        private static readonly AccessTools.FieldRef<CashRegisterWithModules, DV.CabControls.ButtonBase> BuyButton =
            AccessTools.FieldRefAccess<CashRegisterWithModules, DV.CabControls.ButtonBase>("buyButton");

        private static void HearTag(CashRegisterWithModules register, CashRegisterModule tag)
        {
            if (!register.isActiveAndEnabled || BuyButton(register) == null)
                return;
            var heard = AccessTools.MethodDelegate<Action>(AccessTools.Method(typeof(CashRegisterWithModules), "OnUnitsToBuyChanged"), register);
            tag.OnUnitsToBuyChanged -= heard;
            tag.OnUnitsToBuyChanged += heard;
        }
    }

    /// <summary>
    /// When the game exits, the tablet's template can be destroyed before
    /// the shops, whose teardown reads each entry's item and would stop at
    /// the gone one (a <c>NullReferenceException</c> in
    /// <c>GlobalShopController.OnDestroy</c>). Entries whose item is gone are
    /// dropped first.
    /// </summary>
    [HarmonyPatch(typeof(GlobalShopController), "OnDestroy")]
    internal static class TabletShopTeardown
    {
        private static void Prefix(GlobalShopController __instance) =>
            __instance.shopItemsData?.RemoveAll(d => d == null || d.item == null);
    }

    /// <summary>
    /// The shelves place the tags in turn, at random, and stop at the first
    /// that finds no space; it would hang where the tags start. A tablet's tag
    /// left so is hidden.
    /// </summary>
    [HarmonyPatch(typeof(ShopShelves), nameof(ShopShelves.SpawnShopItems))]
    internal static class TabletShelfPlace
    {
        private static void Prefix(Shop shop, out Vector3? __state) => __state = Tag(shop)?.transform.position;

        private static void Postfix(Shop shop, bool __result, Vector3? __state)
        {
            var tag = Tag(shop);
            if (__result || tag == null || !__state.HasValue || tag.transform.position != __state.Value)
                return;
            tag.gameObject.SetActive(false);
            Main.Mod?.Logger.Warning($"No space on the shelves of {shop.name} for the comms tablet; it is not sold there this time");
        }

        private static ScanItemCashRegisterModule Tag(Shop shop) => shop == null || shop.scanItemResourceModules == null ? null
            : shop.scanItemResourceModules.FirstOrDefault(t => t != null && t.sellingItemSpec != null && t.sellingItemSpec.ItemPrefabName == TabletItem.PrefabName);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CommsTablet;
using CommsTablet.Tablet;
using DV;
using HarmonyLib;
using Console = System.Console;

namespace CommsTablet.Check
{
    /// <summary>
    /// Checks the mod's contract with the installed game, without Unity: the
    /// private members it reads and writes, its Harmony targets, the prefab
    /// loads it wraps at the save and shop sites, and its links to
    /// Multiplayer and Custom Car Loader when those are given. Usage:
    /// <c>CommsTablet.Check.exe MANAGED_DIR [--optional MOD_ASSEMBLY | --require MOD_ASSEMBLY | MOD_ASSEMBLY] ...</c>.
    /// </summary>
    internal static class Program
    {
        private static readonly List<string> Failures = new List<string>();
        private static int passed;

        private static int Main(string[] args)
        {
            const string usage = "usage: CommsTablet.Check.exe MANAGED_DIR [--optional MOD_ASSEMBLY | --require MOD_ASSEMBLY | MOD_ASSEMBLY] ...";
            if (args.Length < 1 || !Directory.Exists(args[0]))
            {
                Console.Error.WriteLine(usage);
                return 2;
            }
            var managed = args[0];
            var optionalPaths = new List<string>();
            var requiredPaths = new List<string>();
            for (var i = 1; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg == "--optional" || arg == "--require")
                {
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        Console.Error.WriteLine($"{arg} requires a path\n{usage}");
                        return 2;
                    }
                    (arg == "--optional" ? optionalPaths : requiredPaths).Add(args[++i]);
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"unknown option: {arg}\n{usage}");
                    return 2;
                }
                else
                {
                    requiredPaths.Add(arg);
                }
            }
            var missingRequired = requiredPaths.Where(p => !File.Exists(p)).ToList();
            if (missingRequired.Count > 0)
            {
                foreach (var missing in missingRequired)
                    Console.Error.WriteLine("missing required mod assembly: " + missing);
                return 1;
            }
            var pathsToLoad = optionalPaths.Where(File.Exists).Concat(requiredPaths)
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var searched = new[] { managed, Path.Combine(managed, "UnityModManager") }
                .Concat(pathsToLoad.Select(Path.GetDirectoryName).Where(d => !string.IsNullOrEmpty(d)))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                var name = new AssemblyName(e.Name).Name + ".dll";
                var path = searched.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
                return path != null ? Assembly.LoadFrom(path) : null;
            };
            var mods = pathsToLoad.Select(Assembly.LoadFrom).Select(a => a.GetName().Name).ToList();
            Console.WriteLine("Optional mods loaded: " + (mods.Count > 0 ? string.Join(", ", mods) : "none"));

            Members();
            Targets();
            Mounting();
            LoadSites();
            SwitchBooks(mods);
            GuestBinding();
            SettingsActions();
            StartingKit();
            SettingsRows();
            Release();
            BookletChecks.Run(Check);
            TrackAheadChecks.Run(Check);
            LineChecks.Run(Check);
            if (Environment.GetEnvironmentVariable("TABLET_BENCHMARK") == "1")
                Benchmarks.Run();
            TrainStatusChecks.Run(Check, mods);
            SpotChecks.Run(Check);
            ServiceChecks.Run(Check);
            BoardChecks.Run(Check);
            UnitChecks.Run(Check, mods);
            Optional(mods);

            Console.WriteLine($"{passed} checks passed, {Failures.Count} failed");
            foreach (var failure in Failures)
                Console.WriteLine("FAIL " + failure);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Check(bool ok, string what, string detail = null)
        {
            if (ok) passed++;
            else Failures.Add(string.IsNullOrEmpty(detail) ? what : $"{what} ({detail})");
        }

        private static void Release()
        {
            var mod = typeof(Main).Assembly;
            var settings = mod.GetTypes().Where(t => typeof(UnityModManagerNet.UnityModManager.ModSettings).IsAssignableFrom(t)).Select(t => t.FullName).ToList();
#if IMPERIAL_UNITS
            // #352 (owner, 2026-12-14): one setting, Units, and nothing hidden beside it (private and test builds).
            var drawn = typeof(TabletSettings).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => !f.DeclaringType.Assembly.GetName().Name.StartsWith("UnityModManager")).Select(f => f.Name).ToList();
            Check(settings.SequenceEqual(new[] { typeof(TabletSettings).FullName }) && drawn.SequenceEqual(new[] { "Units" }),
                "the mod's only setting is Units (no developer options or testbeds in Settings.xml)", string.Join(", ", settings.Concat(drawn)));
#else
            // Without IMPERIAL_UNITS (the public release): metric only, no settings of its own, and none of the units setting's code.
            Check(settings.Count == 0, "the mod has no settings of its own (no Settings.xml, nothing hidden there)", string.Join(", ", settings));
            var unitTypes = new[] { "CommsTablet.ImperialLink", "CommsTablet.MapLink", "CommsTablet.TabletSettings", "CommsTablet.Core.Units.UnitsChoice", "CommsTablet.Core.Units.UnitSet" }
                .Where(n => mod.GetType(n, false) != null).ToList();
            Check(unitTypes.Count == 0 && !TabletUnits.Speed && !TabletUnits.Lengths && !TabletUnits.Weights,
                "the build is metric, with no units setting and none of its code", string.Join(", ", unitTypes));
#endif
#if PUBLIC_RELEASE
            var friends = mod.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>().Select(a => a.AssemblyName).ToList();
            Check(friends.SequenceEqual(new[] { "CommsTablet.Check" }), "the public build opens its internals to the contract check alone", string.Join(", ", friends));
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var hooks = mod.GetTypes().SelectMany(t => t.GetMembers(all))
                .Where(m => m.Name.IndexOf("ForTest", StringComparison.Ordinal) >= 0 || m.Name.IndexOf("SelfTest", StringComparison.Ordinal) >= 0)
                .Select(m => $"{m.DeclaringType?.Name}.{m.Name}").Distinct().ToList();
            Check(hooks.Count == 0, "the public build has none of the self-test's hooks", string.Join(", ", hooks));
            Console.WriteLine("Public release build: the self-test's access and hooks checked absent");
#endif
        }

        // Every private member resolves with the type the mod expects.
        private static void Members()
        {
            foreach (var missing in GameMembers.Missing)
                Failures.Add("game member " + missing);
            foreach (var changed in TrackAheadChecks.ChangedSignSteps())
                Failures.Add("the game's sign rules changed, so Core/Ahead/SignLimits.cs needs comparing again: " + changed);
            Check(GameMembers.SummonResolves, "Summon's members");
            Check(GameMembers.SummonRefresh != null, "the crew vehicle's UpdateAvailableVehicles (work trains bought)");
            Check(GameMembers.SpawnResolves, "Spawn's members");
            Check(GameMembers.CargoResolves, "Cargo's members");
            Check(Enum.GetNames(GameMembers.CargoState.FieldType).SequenceEqual(new[] { "EnterLoadMode", "PickCargoAndLoad" }),
                "the cargo loader's states are in the order the tablet steps them");
            Check(GameMembers.RadioModes != null && GameMembers.RadioDisabled != null, "the radio controller's mode list and disabled set");
            Check(Enum.GetNames(GameMembers.SpawnCategory.FieldType).SequenceEqual(new[] { "Loco", "Car" }), "the spawner's categories are Loco, Car");
            Check(Enum.GetNames(GameMembers.SpawnState.FieldType).SequenceEqual(new[]
                { "EnterSpawnMode", "PickCategory", "PickLoco", "PickCarType", "PickCarLivery", "PickDestination" }),
                "the spawner's states are in the order the tablet steps them");
            Check(GameMembers.RenderPageStep != null && GameMembers.RenderPageStep.DeclaringType == typeof(DV.RenderTextureSystem.BookletRender.StaticTextureRenderBase)
                  && AccessTools.DeclaredMethod(typeof(DV.RenderTextureSystem.BookletRender.StaticPagesRender), "GetStaticTemplatePaperData") != null,
                "the booklet render's page step (GetStaticTemplatePaperData), run on the map's copies before their pages are read");
            Check(Enum.GetNames(typeof(DV.Items.JunctionMap.JunctionMapType)).Contains("World") && Enum.GetNames(typeof(DV.Items.JunctionMap.JunctionMapType)).Contains("Station"),
                "the junction map's World and Station pages (the map's route map and booklet)");
            Check(Enum.GetNames(typeof(CommsRadioCrewVehicle.State)).SequenceEqual(new[]
                { "EnterSpawnMode", "PickCrewVehicle", "PickDestination", "ConfirmSummon", "CancelSummon" }),
                "the crew vehicle's states are in the order the tablet steps them");
        }

        // Each Harmony target the mod names is in the game.
        private static void Targets()
        {
            var radio = typeof(CommsRadioController);
            Check(AccessTools.DeclaredMethod(radio, "Awake") != null, "CommsRadioController.Awake (radio registry)");
            Check(AccessTools.DeclaredMethod(radio, "OnDestroy") != null, "CommsRadioController.OnDestroy (radio registry)");
            Check(AccessTools.DeclaredMethod(radio, nameof(CommsRadioController.PlayAudioFromRadio)) != null, "CommsRadioController.PlayAudioFromRadio (quiet steps)");
            Check(AccessTools.DeclaredMethod(typeof(DV.Shops.GlobalShopController), "Awake") != null, "GlobalShopController.Awake (shop)");
            Check(AccessTools.Field(typeof(DV.Shops.ScanItemCashRegisterModule), "itemNameText")?.FieldType.FullName == "TMPro.TextMeshPro"
                  && AccessTools.Field(typeof(DV.Shops.ScanItemCashRegisterModule), "itemPriceText")?.FieldType.FullName == "TMPro.TextMeshPro"
                  && AccessTools.DeclaredMethod(typeof(DV.Shops.ShopShelves), "SpawnShopItems")?.ReturnType == typeof(bool),
                "a shelf tag's name and price texts, and the shelves' placing of tags");
            Check(AccessTools.Field(typeof(DV.CashRegister.CashRegisterWithModules), "buyButton") != null
                  && AccessTools.Method(typeof(DV.CashRegister.CashRegisterWithModules), "OnUnitsToBuyChanged") != null,
                "the cash register's buy button and units handler (shop tag)");
            Check(AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName") != null
                  && AccessTools.Field(typeof(InventoryItemSpec), "itemIconSprite") != null
                  && AccessTools.Field(typeof(InventoryItemSpec), "itemIconSpriteStandard") != null
                  && AccessTools.Field(typeof(InventoryItemSpec), "itemIconSpriteDropped") != null,
                "the inventory spec's prefab name and icon fields");
            Check(AccessTools.Field(typeof(DV.Shops.ShopItemData), "amount") != null, "ShopItemData.amount (shop stock)");
            Check(AccessTools.Field(typeof(LocoSim.Implementations.MechanicalLubricator), "lubricationNormalized")?.FieldType == typeof(LocoSim.Implementations.Port),
                "MechanicalLubricator.lubricationNormalized (SERVICE, #200)");
            Check(new[] { "cargoLoaderControl", "carPaintjobControl" }.All(f => AccessTools.Field(radio, f) is FieldInfo field && field.IsPublic),
                "the radio's public Cargo and Paint modes (pages hidden where the radio has them off)");
            // The tablet's Paint mode takes these over from the stock one when the tablet is built.
            var paint = typeof(CommsRadioPaintjob);
            var taken = new (string name, Type type)[]
            {
                ("signalOrigin", typeof(UnityEngine.Transform)), ("display", typeof(CommsRadioDisplay)),
                ("validMaterial", typeof(UnityEngine.Material)), ("themes", typeof(DV.Customization.Paint.PaintTheme[])),
                ("hoverOverCar", typeof(UnityEngine.AudioClip)), ("confirmSound", typeof(UnityEngine.AudioClip)),
                ("cancelSound", typeof(UnityEngine.AudioClip)), ("trainHighlighter", typeof(UnityEngine.GameObject)),
            };
            var wrong = taken.Where(t => !(AccessTools.Field(paint, t.name) is FieldInfo f && f.IsPublic && f.FieldType == t.type)).Select(t => t.name).ToList();
            Check(wrong.Count == 0, "the stock Paint mode's highlighter, sounds, and themes the tablet takes over", string.Join(", ", wrong));
            Check(AccessTools.Field(typeof(CommsRadioCargoLoader), "confirmSound") is FieldInfo confirm && confirm.IsPublic,
                "the cargo loader's confirm sound");
            Check(AccessTools.Property(typeof(DV.ThingTypes.DVObjectModel), "CarTypeToLoadableCargo") != null,
                "the game's cargo-by-car-type table (Cargo page)");
            // The VR pointer (tracker #46): the telegrab scan it re-aims, the data it sets, and the game facts it rests on.
            Check(AccessTools.DeclaredMethod(typeof(TeleGrab), "UpdateTelegrabData") != null, "TeleGrab.UpdateTelegrabData (VR pointer)");
            Check(AccessTools.PropertySetter(typeof(TeleGrab), nameof(TeleGrab.CurrentTelegrabData)) != null, "TeleGrab.CurrentTelegrabData's setter (VR pointer)");
            Check(AccessTools.Field(typeof(DV.VR.TelegrabbableInteractionTarget), "handler") is FieldInfo handler && handler.FieldType == typeof(DV.VR.TelegrabInteractionHandler),
                "a telegrab target's handler (VR pointer: a button another hand is pressing is passed over)");
            Check(Loads(AccessTools.Method(typeof(TransmogrifyControllers), "AddTelegrab"), "Inventory"),
                "the telegrab beam's layers include Inventory, the tablet buttons' layer " + CommsTablet.Tablet.TabletItem.ControlLayer);
            Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(DV.CabControls.VRTK.ButtonVRTK), "Awake"))
                    .Any(i => i.operand is MethodInfo m && m.IsGenericMethod && m.Name == "AddComponent" && m.GetGenericArguments()[0] == typeof(DV.VR.TelegrabbableButton)),
                "a VR cab button adds its own telegrab target (each tablet button is one)");
        }

        private static bool Loads(MethodBase method, string text) =>
            method != null && PatchProcessor.GetOriginalInstructions(method).Any(i => i.operand is string s && s == text);

        // The save and shop sites still load a prefab by name, which the tablet's lookup wraps.
        private static void LoadSites()
        {
            var sites = TabletLoading.TargetMethods().ToList();
            Check(sites.Count == 2 && sites.All(s => s != null), "the saved-item and bought-item load sites exist");
            foreach (var site in sites.Where(s => s != null))
            {
                var loads = PatchProcessor.GetOriginalInstructions(site)
                    .Count(i => i.operand is MethodInfo m && TabletLoading.IsLoader(m));
                Check(loads > 0, $"{site.DeclaringType?.Name}.{site.Name} loads a prefab by name ({loads} found)");
            }
            var stock = AccessTools.GetDeclaredMethods(typeof(UnityEngine.Resources))
                .First(m => m.Name == "Load" && !m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
            Check(TabletLoading.IsLoader(stock), "Resources.Load(string) counts as a loader");
            Check(!TabletLoading.IsLoader(AccessTools.Method(typeof(Program), nameof(Describe))), "an unrelated method does not");
        }

        private static UnityEngine.Object Describe(string _) => null;

        // The tablet is a stock gadget item (decision 18): the members its build, its use, and the retirement of guests' tablets use.
        private static void Mounting()
        {
            var item = typeof(DV.Customization.Gadgets.GadgetItem);
            Check(AccessTools.Field(item, "gadgetPrefab")?.FieldType == typeof(DV.Customization.Gadgets.GadgetBase)
                  && AccessTools.Field(item, "onlyPlaceInOneAxis")?.FieldType == typeof(bool),
                "the gadget item's gadget prefab and one-axis placement (the tablet's mounted form)");
            Check(AccessTools.DeclaredMethod(item, "OnUsed", Type.EmptyTypes) != null && AccessTools.DeclaredMethod(item, "Update", Type.EmptyTypes) != null,
                "GadgetItem.OnUsed and Update (placement only while aimed at a free mount)");
            Check(GameMembers.GadgetContext != null && GameMembers.GadgetPlace != null
                  && new[] { "reachOverride", "telegrab", "isPressed", "wasPressed" }.All(f => AccessTools.Field(typeof(DV.Customization.Gadgets.GadgetItem.GadgetPlacingContext), f)?.IsPublic == true),
                "the gadget item's placing context and place flag");
            Check(AccessTools.DeclaredMethod(typeof(DV.Customization.Gadgets.GadgetHandBase), "OnUpdate",
                      new[] { typeof(DV.Customization.Gadgets.GadgetBase), typeof(UnityEngine.Rigidbody), typeof(DV.Customization.Gadgets.MountPoint), typeof(bool) }) != null
                  && AccessTools.Field(typeof(DV.Customization.Gadgets.GadgetHandNonVR), "grabber")?.IsPublic == true,
                "the empty hand's gadget update and its grabber (no removal highlight over the mounted screen's buttons)");
            var gadget = typeof(DV.Customization.Gadgets.GadgetBase);
            var fields = new (string name, Type type)[]
            {
                ("boundsCenter", typeof(UnityEngine.Vector3)), ("boundsSize", typeof(UnityEngine.Vector3)), ("requiredMountPoints", typeof(int)),
                ("removalMethod", typeof(DV.Customization.Gadgets.GadgetBase.GadgetRemovalMethod)),
                ("vrIgnoreColliders", typeof(UnityEngine.Collider[])), ("highlightMeshes", typeof(UnityEngine.MeshFilter[])),
            };
            var wrong = fields.Where(f => AccessTools.Field(gadget, f.name)?.FieldType != f.type).Select(f => f.name).ToList();
            Check(wrong.Count == 0, "the gadget's bounds, mount points, removal, and highlight fields (the mounted form)", string.Join(", ", wrong));
            Check(AccessTools.Field(typeof(DV.Customization.TrainCarCustomization.TrainCarCustomizerBase), "requirements")?.FieldType
                  == typeof(DV.Customization.TrainCarCustomization.TrainCarCustomizerBase.TrainCarRequirements),
                "the customizer's requirements (a self-powered screen, in a cab)");
            Check(AccessTools.Property(gadget, "GadgetItem")?.GetMethod?.IsPublic == true && AccessTools.Property(gadget, "MountedOn") != null,
                "the gadget's item and mount (the mounted screen shows the item's tablet)");
            var controller = typeof(StartingItemsController);
            var kit = AccessTools.DeclaredMethod(controller, "GetStartingItemsPrefabs", new[] { typeof(SaveGameData) });
            Check(kit != null && kit.ReturnType == typeof(List<DV.Items.StartingItems.StartingItem>), "StartingItemsController.GetStartingItemsPrefabs (the tablet in the starting kit)");
            var combine = AccessTools.DeclaredMethod(controller, "CombineAndResolveIllegalDuplicates");
            Check(combine != null && combine.ReturnType == typeof(List<StorageItemData>), "StartingItemsController.CombineAndResolveIllegalDuplicates (saved guest tablets renamed)");
            Check(AccessTools.Field(typeof(StorageItemData), "itemPrefabName") is FieldInfo name && name.IsPublic && !name.IsInitOnly && name.FieldType == typeof(string),
                "a saved item's prefab name can be rewritten");
        }

        // The guest contract binds a well-formed guest, and refuses another contract or a wrong signature at binding.
        private static void GuestBinding()
        {
            Check(GuestContract.Min == 1 && GuestContract.Max == 3, "the tablet takes guest contracts 1 to 3");
            var good = Guests.GuestApp.Bind(typeof(GoodGuest), "GoodGuest", out var why);
            Check(good != null && good.Id == "good" && good.Tablet == "Good_Tablet" && good.Contract == 1 && !good.CarFirst, "a well-formed guest binds", why);
            Check(Guests.GuestApp.Bind(typeof(LaterGuest), "LaterGuest", out why) == null && why != null && why.Contains("99") && why.Contains("1 to 3"),
                "a guest of another contract is refused, naming both versions", why);
            var car = Guests.GuestApp.Bind(typeof(CarGuest), "CarGuest", out why);
            Check(car != null && car.Contract == 2 && car.CarFirst && car.BeamColor() == UnityEngine.Color.red,
                "a contract-2 guest with Fits and Chosen binds car first, with its beam", why);
            var plain = Guests.GuestApp.Bind(typeof(PlainGuest2), "PlainGuest2", out why);
            Check(plain != null && plain.Contract == 2 && !plain.CarFirst && plain.BeamColor() == null, "a contract-2 guest without them binds as before", why);
            Check(Guests.GuestApp.Bind(typeof(HalfCarGuest), "HalfCarGuest", out why) == null && why != null && why.Contains("Fits and Chosen"),
                "a car-first guest needs both Fits and Chosen", why);
            var older = Guests.GuestApp.Bind(typeof(OldCarGuest), "OldCarGuest", out why);
            Check(older != null && !older.CarFirst, "a contract-1 guest's Fits is not read: it is not car first", why);
            Check(Guests.GuestApp.Bind(typeof(WrongGuest), "WrongGuest", out why) == null && why != null && why.Contains("Open") && why.Contains("wrong signature"),
                "a guest whose Open has the wrong signature is refused at binding", why);
        }

        private static void SettingsActions()
        {
            var good = ModActions.Bind(typeof(GoodActions), "GoodActions", out var why);
            var list = good?.List();
            Check(good != null && list.Count == 2 && list[0].Index == 0 && list[0].Label == "Give a" && list[0].Help == "help a"
                  && list[1].Index == 2 && list[1].Label == "Give c" && list[1].Help == null,
                "Actions with Act bind; an empty label is skipped, the others keep their place in the mod's list and their help", why);
            Check(good != null && good.Run(list[0]) == "did 0" && good.Run(list[1]) == "Give c: nothing happened" && !good.Failed,
                "Act's notice is shown; a null one says nothing happened", good == null ? why : good.Run(list[1]));
            Check(ModActions.Bind(typeof(HalfActions), "HalfActions", out why) == null && why != null && why.Contains("without Act"),
                "Actions without Act gives no buttons", why);
            Check(ModActions.Bind(typeof(HelpOnlyActions), "HelpOnlyActions", out why) == null && why != null && why.Contains("neither"),
                "ActionHelp alone gives no buttons", why);
            Check(ModActions.Bind(typeof(WrongActions), "WrongActions", out why) == null && why != null && why.Contains("Act") && why.Contains("wrong signature"),
                "an Act with the wrong signature gives no buttons", why);
            var mismatched = ModActions.Bind(typeof(MismatchedActions), "MismatchedActions", out why)?.List();
            Check(mismatched != null && mismatched.Count == 2 && mismatched.All(a => a.Help == null), "help of another length is dropped, the buttons kept", why);
            var throwing = ModActions.Bind(typeof(ThrowingActions), "ThrowingActions", out why);
            var thrown = throwing?.Run(throwing.List()[0]);
            Check(throwing != null && thrown != null && thrown.Contains("failed") && throwing.Failed && throwing.List().Count == 0,
                "an Act that throws is contained: the buttons are hidden for the session", thrown ?? why);
            var own = ModActions.Own().List();
            Check(own.Count == 1 && own[0].Label == ModActions.OwnLabel && own[0].Help != null, "the tablet's own section has \"Give me a comms tablet\"",
                string.Join(", ", own.Select(a => a.Label)));
            Check(ModSettingsLink.Rank(ModSettingsLink.OwnId) > ModSettingsLink.Rank("SomeOtherMod"), "the tablet's own section comes after the other mods'");

            // The mods' own classes, where their builds are loaded here: bound, their buttons read (static arrays; Act is not called).
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("Realistic") || a.GetName().Name.StartsWith("AIEngineer")))
            {
                Type type;
                try
                {
                    type = assembly.GetType(assembly.GetName().Name + "." + ModActions.ClassName, false);
                }
                catch (Exception)
                {
                    continue;
                }
                if (type == null)
                {
                    Console.WriteLine($"{assembly.GetName().Name} {assembly.GetName().Version}: no {ModActions.ClassName}");
                    continue;
                }
                var bound = ModActions.Bind(type, assembly.GetName().Name, out why);
                List<ModAction> buttons = null;
                try
                {
                    buttons = bound?.List();
                }
                catch (Exception e)
                {
                    why = e.GetBaseException().Message;
                }
                Console.WriteLine($"{assembly.GetName().Name}'s Equipment: " + (buttons != null ? string.Join("; ", buttons.Select(b => $"{b.Index} \"{b.Label}\" ({b.Help ?? "no help"})")) : why));
                Check(bound != null && buttons != null && buttons.Count > 0 && !bound.Failed,
                    $"{assembly.GetName().Name}'s {ModActions.ClassName} binds and lists its buttons",
                    buttons != null ? string.Join("; ", buttons.Select(b => $"{b.Index} {b.Label} ({b.Help ?? "no help"})")) : why);
            }
        }

        private static void StartingKit()
        {
            Check(Tablet.TabletStartingItems.Included("FreeRoam", 0) && Tablet.TabletStartingItems.Included(null, null),
                "outside a career (the sandbox), every save starts with a tablet, whatever its starting equipment");
            Check(!Tablet.TabletStartingItems.Included("Career", 0) && !Tablet.TabletStartingItems.Included("Career", null),
                "a career with the Basic starting equipment (or none recorded) does not, merged guests or not (tracker #21)");
            Check(Tablet.TabletStartingItems.Included("Career", 1) && Tablet.TabletStartingItems.Included("Career", 2),
                "a career with the Expanded or Engineer starting equipment does");
            Check((int)GameParams.StartingItemsType.Basic == 0 && (int)GameParams.StartingItemsType.Expanded == 1 && (int)GameParams.StartingItemsType.Engineer == 2,
                "the game numbers its starting equipment Basic 0, Expanded 1, Engineer 2, as the rule reads them");
        }

        // The Settings app reads settings as Unity Mod Manager's window does (decision 19), presented as decision 20 has it.
        private static void SettingsRows()
        {
            var probe = new ProbeSettings();
            var rows = new List<SettingRow>();
            ModSettingsLink.Walk(probe, typeof(ProbeSettings), UnityModManagerNet.DrawFieldMask.OnlyDrawAttr, null, rows, null, 0);
            string Shape(IEnumerable<SettingRow> read) => string.Join(", ", read.Select(r => $"{r.Kind} {r.Field?.Name ?? r.Label}".TrimEnd()));
            var shape = Shape(rows);
            Check(shape == "Heading Probe, Toggle Switch, Choice Pick, Number Number, Space, Number Count, Toggle Dependent, Shown Key, Shown Text, Heading Box, Toggle On, "
                  + "Heading Pair, Number A, Toggle Later, Choice Season, Choice Named",
                "settings rows follow Unity Mod Manager's drawing: headings, spaces, switches, choices, numbers, shown values, boxes, VisibleOn, no undrawn or window-only fields", shape);
            var number = rows.First(r => r.Field?.Name == "Number");
            var count = rows.First(r => r.Field?.Name == "Count");
            Check(Math.Abs(number.Step - 0.5) < 1e-9 && (float)number.Stepped(true) == 5.5f && count.Step == 1 && (int)count.Stepped(false) == 2,
                "a number steps by a twentieth of its range at its precision, a whole number by 1", $"{number.Step}, {count.Step}");
            var pick = rows.First(r => r.Field?.Name == "Pick");
            Check(pick.Cycled(true).ToString() == "Third" && pick.Cycled(false).ToString() == "First", "a choice cycles through its values");
            Check(rows.First(r => r.Field?.Name == "Switch").Description == "Shown under the label" && rows.First(r => r.Field?.Name == "Pick").Description == null,
                "a Draw tooltip becomes the row's description");
            Check(rows.First(r => r.Kind == SettingKind.Space).Space == 10f, "a Space keeps its height");
            var later = rows.First(r => r.Field?.Name == "Later");
            Check(later.Label == "Takes effect later" && later.Badge == "Restart", "a label ending (restart) loses the suffix to a Restart badge", $"{later.Label} / {later.Badge}");
            Check(ModSettingsLink.Badged("Code delay, s (next load)", out var badge) == "Code delay, s" && badge == "Next load"
                  && ModSettingsLink.Badged("Fireboxes (restart required)", out badge) == "Fireboxes" && badge == "Restart"
                  && ModSettingsLink.Badged("Plain", out badge) == "Plain" && badge == null, "(next load) and (restart required) are badges too; a plain label has none");
            Check(rows.First(r => r.Field?.Name == "Season").Text == "Spring or autumn" && rows.First(r => r.Field?.Name == "Named").Text == "The first",
                "a choice shows its value in words, or the name the mod gives it",
                $"{rows.First(r => r.Field?.Name == "Season").Text} / {rows.First(r => r.Field?.Name == "Named").Text}");
            var words = new[] { "BuyInCareer", "S282Stoker", "UICDistributor", "High", "springOrAutumn", "Never_fitted" }.Select(ModSettingsLink.Words).ToArray();
            Check(words.SequenceEqual(new[] { "Buy in career", "S282 stoker", "UIC distributor", "High", "Spring or autumn", "Never fitted" }),
                "enum names split into words, acronyms and numbers kept", string.Join(" | ", words));
            var a = rows.First(r => r.Field?.Name == "A");
            a.Field.SetValue(a.Container, 9);
            a.WriteBack?.Invoke();
            Check(probe.Pair.A == 9, "a change inside a struct box goes back into its owner");
            probe.Switch = false;
            rows.Clear();
            ModSettingsLink.Walk(probe, typeof(ProbeSettings), UnityModManagerNet.DrawFieldMask.OnlyDrawAttr, null, rows, null, 0);
            Check(rows.All(r => r.Field?.Name != "Dependent"), "a row shown only with a switch on hides with it off (VisibleOn)");
            // Window-only rows (decision 20's convention): read only while the mod's own window draws.
            ProbeSettings.Window = true;
            rows.Clear();
            ModSettingsLink.Walk(probe, typeof(ProbeSettings), UnityModManagerNet.DrawFieldMask.OnlyDrawAttr, null, rows, null, 0);
            ProbeSettings.Window = false;
            var developer = Shape(rows.SkipWhile(r => r.Label != "Developer"));
            Check(developer == "Heading Developer, Toggle WindowOnly",
                "#Property rules: an instance flag shows a window-only row only in the window; #Merged hides; a static flag (not found by Unity Mod Manager) and a missing one hide their rows", developer);
            Check(ModSettingsLink.DependsOn("#InModWindow|True", probe, typeof(ProbeSettings)) == false && ModSettingsLink.DependsOn("#Merged|True", probe, typeof(ProbeSettings)) == true
                  && ModSettingsLink.DependsOn("#StaticWindow|False", probe, typeof(ProbeSettings)) == null && ModSettingsLink.DependsOn("#Missing|True", probe, typeof(ProbeSettings)) == null
                  && ModSettingsLink.DependsOn("#Name|x", probe, typeof(ProbeSettings)) == null,
                "a #Property rule reads an instance bool property as Unity Mod Manager 0.32.4 does; a static, missing, or string property is unreadable");
            Check(ModSettingsLink.Flowing("A tooltip broken\nfor the hover box,\r\n  as the mods break it.\n\nA second paragraph.") == "A tooltip broken for the hover box, as the mods break it.\nA second paragraph."
                  && ModSettingsLink.Flowing("  ") == null, "a tooltip's line breaks are joined into flowing text, a blank line kept as a paragraph's end");
            var order = ModSettingsLink.Ordered(new[] { "Zeta", "CommsTabletSelfTest", "MurphySignals", "AIEngineer", "RealisticFiring", "Alpha", "RealisticStackEffects", "RealisticBrakes" },
                id => id, id => id).ToArray();
#if PUBLIC_RELEASE
            // The public build knows nothing of the self-test: its id sorts as any other mod's.
            Check(order.SequenceEqual(new[] { "RealisticFiring", "AIEngineer", "RealisticBrakes", "RealisticStackEffects", "MurphySignals", "Alpha", "CommsTabletSelfTest", "Zeta" }),
                "the mods list is in the owner's order, others by name (the public build has no place for the self-test)", string.Join(", ", order));
#else
            Check(order.SequenceEqual(new[] { "RealisticFiring", "AIEngineer", "RealisticBrakes", "RealisticStackEffects", "MurphySignals", "Alpha", "Zeta", "CommsTabletSelfTest" }),
                "the mods list is in the owner's order, others by name, the self-test last", string.Join(", ", order));
#endif
            Check(ModSettingsLink.Excluded("SnowPlows", "Snow Plows") && ModSettingsLink.Excluded("MurphyOps", "MurphyOps (Murphy Branch operations)")
                  && ModSettingsLink.Excluded("MurphyOpsProbe", "MurphyOps Phase 0 probe") && !ModSettingsLink.Excluded("MurphySignals", "MurphySignals (Murphy Branch signals and CTC)")
                  && !ModSettingsLink.Excluded("RealisticFiring", "Realistic Firing"), "Snow Plows, MurphyOps, and probes are kept off the tablet; the rest are not");
            foreach (var type in AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name != "CommsTablet.Check")
                         .SelectMany(x => { try { return x.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); } })
                         .Where(t => { try { return t.IsClass && !t.IsAbstract && typeof(UnityModManagerNet.UnityModManager.ModSettings).IsAssignableFrom(t)
                                     && t != typeof(UnityModManagerNet.UnityModManager.ModSettings) && t.GetConstructor(Type.EmptyTypes) != null; } catch (Exception) { return false; } }))
            {
                var read = new List<SettingRow>();
                string error = null;
                try
                {
                    ModSettingsLink.Walk(Activator.CreateInstance(type), type, UnityModManagerNet.DrawFieldMask.OnlyDrawAttr, null, read, null, 0);
                }
                catch (Exception e)
                {
                    error = e.GetBaseException().Message;
                }
                Console.WriteLine($"Settings of {type.FullName}: " + (error ?? string.Join(", ", read.GroupBy(r => r.Kind).Select(g => $"{g.Count()} {g.Key}"))));
                // COMMS_TABLET_ROWS=<settings type> prints that type's rows as the Settings app lists them, in order (a review aid).
                if (error == null && Environment.GetEnvironmentVariable("COMMS_TABLET_ROWS") == type.FullName)
                    foreach (var row in read)
                        Console.WriteLine($"  {row.Kind,-7} {row.Label}{(row.Badge != null ? $" [{row.Badge}]" : "")}{(row.Field != null ? $" ({row.Field.Name})" : "")}"
                                          + (row.Kind == SettingKind.Number ? $" {row.Text}{(row.Bounded ? $", {row.Min} to {row.Max}" : "")}, step {row.Step}" : row.Kind == SettingKind.Choice ? $" {row.Text}" : ""));
                // Murphy Imperial draws its own window (OnGUI, no [Draw] fields): the tablet says there is nothing to change.
                if (type.FullName == "MurphyImperial.Settings")
                    Check(error == null && read.All(r => r.Kind == SettingKind.Heading), "Murphy Imperial's settings (its own window) read as nothing to change, without an error", error);
                else
                    Check(error == null && read.Any(r => r.Kind != SettingKind.Heading), $"{type.FullName} reads into settings rows", error);
                // A mod's one-time actions (Realistic Firing 1.23.0's give and renew switches) never become rows.
                var oneTime = read.Where(r => r.Field != null && ModSettingsLink.OneTimeFields.Contains(r.Field.Name)).Select(r => r.Field.Name).ToList();
                Check(oneTime.Count == 0, $"{type.FullName}: no one-time action on the tablet", string.Join(", ", oneTime));
            }
            // The probe's one-time actions: by their label, and by a name Realistic Firing uses.
            var probeRows = new List<SettingRow>();
            ModSettingsLink.Walk(new ProbeSettings(), typeof(ProbeSettings), UnityModManagerNet.DrawFieldMask.OnlyDrawAttr, null, probeRows, null, 0);
            Check(!probeRows.Any(r => r.Field != null && (r.Field.Name == "DoItNow" || r.Field.Name == "GiveFireIron")),
                "a switch labeled 'unticks itself', or named as one of Realistic Firing's one-time actions, is kept off the tablet");
        }

        public enum Pick { First, Second, Third }

        public enum Season { Summer, SpringOrAutumn, Winter }

        public enum Named { [UnityEngine.InspectorName("The first")] First, Second }

        public struct Pair
        {
            [UnityModManagerNet.Draw("A")] public int A;
            public Pair(int a) { A = a; }
        }

        public sealed class Box
        {
            [UnityModManagerNet.Draw("On")] public bool On = false;
        }

        public sealed class ProbeSettings : UnityModManagerNet.UnityModManager.ModSettings
        {
            [UnityEngine.Header("Probe")]
            [UnityModManagerNet.Draw("A switch", Tooltip = "Shown under the label")] public bool Switch = true;
            [UnityModManagerNet.Draw("A choice", UnityModManagerNet.DrawType.ToggleGroup)] public Pick Pick = Program.Pick.Second;
            [UnityModManagerNet.Draw("A number", UnityModManagerNet.DrawType.Slider, Min = 0, Max = 10, Precision = 1)] public float Number = 5f;
            [UnityEngine.Space(10)]
            [UnityModManagerNet.Draw("A count", Min = 1, Max = 20)] public int Count = 3;
            [UnityModManagerNet.Draw("Only with the switch", VisibleOn = "Switch|True")] public bool Dependent = false;
            [UnityModManagerNet.Draw("A key")] public UnityModManagerNet.KeyBinding Key = new UnityModManagerNet.KeyBinding();
            [UnityModManagerNet.Draw("A text")] public string Text = "text";
            [UnityModManagerNet.Draw("Box", Box = true)] public Box Box = new Box();
            [UnityModManagerNet.Draw("Pair")] public Pair Pair = new Pair(1);
            [UnityModManagerNet.Draw(UnityModManagerNet.DrawType.Ignore)] public bool Ignored = false;
            [UnityModManagerNet.Draw("Takes effect later (restart)")] public bool Later = false;
            [UnityModManagerNet.Draw("Season")] public Season Season = Program.Season.SpringOrAutumn;
            [UnityModManagerNet.Draw("Do it now (unticks itself)")] public bool DoItNow = false;
            [UnityModManagerNet.Draw("Put a tool in front of me")] public bool GiveFireIron = false;
            [UnityModManagerNet.Draw("Named")] public Named Named = Program.Named.First;
            [UnityEngine.Header("Developer")]
            [UnityModManagerNet.Draw("Window only", VisibleOn = "#InModWindow|True")] public bool WindowOnly = false;
            [UnityModManagerNet.Draw("Window only, a static flag", VisibleOn = "#StaticWindow|True")] public bool StaticOnly = false;
            [UnityModManagerNet.Draw("Pointless while merged", InvisibleOn = "#Merged|True")] public bool NotMerged = false;
            [UnityModManagerNet.Draw("An unreadable rule", VisibleOn = "#Missing|True")] public bool Unreadable = false;
            public int Undrawn = 7;

            internal static bool Window;
            public bool InModWindow => Window;
            public static bool StaticWindow => Window;
            public bool Merged => true;
            public string Name => "x";
        }

        // Guest classes for the binding checks: never called.
        public static class GoodActions
        {
            public static string[] Actions() => new[] { "Give a", "", "Give c" };
            public static string[] ActionHelp() => new[] { "help a", "unused", "" };
            public static string Act(int index) => index == 0 ? "did 0" : null;
        }

        public static class HalfActions
        {
            public static string[] Actions() => new[] { "Give a" };
        }

        public static class HelpOnlyActions
        {
            public static string[] ActionHelp() => new[] { "help a" };
        }

        public static class WrongActions
        {
            public static string[] Actions() => new[] { "Give a" };
            public static string Act(string action) => action;
        }

        public static class MismatchedActions
        {
            public static string[] Actions() => new[] { "Give a", "Give b" };
            public static string[] ActionHelp() => new[] { "help a" };
            public static string Act(int index) => "done";
        }

        public static class ThrowingActions
        {
            public static string[] Actions() => new[] { "Give a" };
            public static string Act(int index) => throw new InvalidOperationException("no game");
        }

        internal static class GoodGuest
        {
            public const int Contract = 1;
            public const string Id = "good", Name = "Good", Tablet = "Good_Tablet";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet, Action invalidate, Action<int, UnityEngine.Rect, bool> placeSlot,
                Action<int> hideSlotsFrom, int slotCount, bool vr) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
            public static bool Use(int view) => false;
            public static bool Scroll(int view, bool forward) => false;
        }

        // Contract 2's car-first members, on a guest otherwise like GoodGuest.
        internal static class CarGuest
        {
            public const int Contract = 2;
            public const string Id = "car", Name = "Car";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet, Action invalidate, Action<int, UnityEngine.Rect, bool> placeSlot,
                Action<int> hideSlotsFrom, int slotCount, bool vr) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
            public static bool Use(int view) => false;
            public static bool Fits(TrainCar car) => true;
            public static void Chosen(int view, TrainCar car) { }
            public static UnityEngine.Color BeamColor() => UnityEngine.Color.red;
        }

        internal static class PlainGuest2
        {
            public const int Contract = 2;
            public const string Id = "plain2", Name = "Plain";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet, Action invalidate, Action<int, UnityEngine.Rect, bool> placeSlot,
                Action<int> hideSlotsFrom, int slotCount, bool vr) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
        }

        internal static class HalfCarGuest
        {
            public const int Contract = 2;
            public const string Id = "half", Name = "Half";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet, Action invalidate, Action<int, UnityEngine.Rect, bool> placeSlot,
                Action<int> hideSlotsFrom, int slotCount, bool vr) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
            public static bool Fits(TrainCar car) => true;
        }

        internal static class OldCarGuest
        {
            public const int Contract = 1;
            public const string Id = "old", Name = "Old";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet, Action invalidate, Action<int, UnityEngine.Rect, bool> placeSlot,
                Action<int> hideSlotsFrom, int slotCount, bool vr) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
            public static bool Fits(TrainCar car) => true;
            public static void Chosen(int view, TrainCar car) { }
        }

        internal static class LaterGuest
        {
            public const int Contract = 99;
            public const string Id = "later", Name = "Later";
        }

        internal static class WrongGuest
        {
            public const int Contract = 1;
            public const string Id = "wrong", Name = "Wrong";
            public static UnityEngine.Texture2D Icon() => null;
            public static bool Available() => true;
            public static int Open(UnityEngine.RectTransform region, UnityEngine.GameObject tablet) => 0;
            public static void Close(int view) { }
            public static void Shown(int view, bool shown) { }
            public static void Held(int view, bool held) { }
            public static void Update(int view) { }
            public static void Draw(int view) { }
            public static void Pressed(int view, int slot) { }
            public static UnityEngine.Rect PressArea(int view) => default;
            public static void PressAt(int view, UnityEngine.Vector2 canvas) { }
        }

        /// <summary>
        /// DV Car Changer (the Change page): pinned to 1.5.4. Without its
        /// assemblies the link resolves nothing and the page stays hidden; with
        /// them (scripts/fetch-check-mods.sh puts 1.5.4's in .deps/), its
        /// Info.json must name the pinned version and every member the page
        /// calls must resolve with the type it is used as.
        /// </summary>
        private static void CarChanger(List<string> mods)
        {
            Check(CarChangerLink.Pinned == "1.5.4" && CarChangerLink.Accepts("1.5.4") && !CarChangerLink.Accepts("1.5.5")
                  && !CarChangerLink.Accepts("1.5") && !CarChangerLink.Accepts(null),
                "the Change page accepts Car Changer 1.5.4 alone");
            if (!mods.Contains("CarChanger.Game"))
            {
                Check(!CarChangerLink.Resolves && !CarChangerLink.Present, "without Car Changer, the Change page's link finds nothing and the page stays hidden");
                return;
            }
            var game = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "CarChanger.Game");
            var info = Directory.GetFiles(Path.GetDirectoryName(game.Location)).FirstOrDefault(f => Path.GetFileName(f).Equals("Info.json", StringComparison.OrdinalIgnoreCase));
            var version = info == null ? null : System.Text.RegularExpressions.Regex.Match(File.ReadAllText(info), "\"Version\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
            Check(CarChangerLink.Accepts(version), $"the Car Changer given is the pinned {CarChangerLink.Pinned}", $"its Info.json says {version ?? "nothing"}");
            Check(CarChangerLink.Resolves, "Car Changer's members the Change page calls", string.Join(", ", CarChangerLink.Missing()));
            var config = AccessTools.TypeByName("CarChanger.Common.ModelConfig");
            var applied = AccessTools.TypeByName("CarChanger.Game.Components.AppliedChange");
            if (config == null || applied == null)
                return;
            var loaded = AccessTools.Field(AccessTools.TypeByName("CarChanger.Game.ChangeManager"), "LoadedConfigs");
            Check(loaded != null && loaded.IsStatic && loaded.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(DV.ThingTypes.TrainCarLivery), typeof(List<>).MakeGenericType(config)),
                "Car Changer's LoadedConfigs maps a livery to its list of modifications");
            Check(typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(applied) && AccessTools.Field(applied, "Config")?.FieldType == config,
                "a change on a car is a component carrying its modification (taken off by destroying it)");
            Check(AccessTools.Method(applied, "AddChange", new[] { typeof(TrainCar), config }) is MethodInfo add && add.IsStatic && add.ReturnType == applied,
                "Car Changer's AddChange(car, modification) adds the change's component");
            Check(AccessTools.Method(AccessTools.TypeByName("CarChanger.Game.Extensions"), "GetAppliedChanges", new[] { typeof(TrainCar) }) is MethodInfo get
                  && get.IsStatic && get.ReturnType == typeof(List<>).MakeGenericType(applied),
                "Car Changer's GetAppliedChanges(car) lists the changes on a car, as it saves them");
            Check(AccessTools.Method(config, "CanCombine", new[] { config, config }) is MethodInfo combine && combine.IsStatic && combine.ReturnType == typeof(bool),
                "Car Changer's CanCombine(a, b), the rule for clashes");
            Check(AccessTools.Field(config, "ModificationId")?.FieldType == typeof(string) && AccessTools.Property(config, "LocalizationKey")?.PropertyType == typeof(string),
                "a modification's id and the key of its name");
            Check(typeof(ICommsRadioMode).IsAssignableFrom(CarChangerLink.RadioMode), "Car Changer's radio mode, which the page follows, is a comms radio mode");
            // Saving: Car Changer writes each car's changes from its components when the game saves, and puts them back as cars spawn.
            var saving = AccessTools.TypeByName("CarChanger.Game.Patches.SaveGameManagerPatches");
            var spawning = AccessTools.TypeByName("CarChanger.Game.Patches.CarSpawnerPatches");
            Check(saving != null && AccessTools.Method(saving, "InjectSaveData") != null && AccessTools.Method(saving, "ExtractSaveData") != null
                  && spawning != null && AccessTools.Method(spawning, "DoInitialSetup") != null,
                "Car Changer saves the changes on each car and restores them as cars spawn");
        }

        /// <summary>
        /// The switch books: the touch cells the map reads, sized from the
        /// map's own grid, and Double Track's maps (CommsTablet.Books), their
        /// drawings, Harmony targets, order, and stand-down rule. With Double
        /// Track 2.1.1's assembly given (scripts/fetch-check-mods.sh), the list
        /// of its switches the maps read must be there.
        /// </summary>
        private static void SwitchBooks(List<string> mods)
        {
            UnityEngine.Vector2 V(float x, float y) => new UnityEngine.Vector2(x, y);
            UnityEngine.Vector2Int G(int x, int y) => new UnityEngine.Vector2Int(x, y);
            bool Near(UnityEngine.Vector2 a, UnityEngine.Vector2 b) => (a - b).sqrMagnitude < 1e-4f;
            var route = Map.BookletReader.TouchArea(G(32, 32), G(40, 40));
            Check(Near(route, V(1600, 1600)) && Near(Map.BookletReader.TouchArea(G(23, 31), G(23, 31)), V(1150, 1550)),
                "the touch area is the game's own grid at 50 units, whatever grid a mod gives", $"{route}");
            Check(Near(Map.BookletReader.CellMiddle(V(1600, 1600), V(1600, 1600), G(32, 32), G(0, 31)), V(25, 1575))
                  && Near(Map.BookletReader.CellMiddle(V(2000, 1800), V(1600, 1600), G(32, 32), G(0, 0)), V(225, 125)),
                "a stock route-map cell is 50 units, centred on the page");
            Check(Near(Map.BookletReader.CellMiddle(V(1600, 1600), V(1600, 1600), G(40, 40), G(0, 39)), V(20, 1580))
                  && Near(Map.BookletReader.CellMiddle(V(1600, 1600), V(1600, 1600), G(40, 40), G(20, 20)), V(820, 820)),
                "a re-laid 40 x 40 route map's cell is 40 units (the game's touch area over the grid)");
            Check(Map.BookletReader.TouchArea(G(0, 0), G(40, 40)) == V(2000, 2000), "a grid the data lacks is taken as the given one");

            var drawing = CommsTablet.Books.RouteMapBook.Spec;
            Check(drawing != null && drawing.layout == "Normal" && drawing.grid == 40 && Math.Abs(drawing.Cell - 40f) < 1e-4f
                  && drawing.switches.Count == 158 && drawing.doubleTrack.Count == 85 && drawing.stockCells.Count == 73
                  && drawing.doubleTrack.Count + drawing.bookletOnly.Count == 114,
                "the route map's drawing loads from the assembly: Normal, 40 x 40, 73 stock and 85 Double Track switches of its 114",
                drawing == null ? "missing" : $"{drawing.layout} {drawing.grid} {drawing.switches.Count} {drawing.doubleTrack.Count} {drawing.stockCells.Count}");
            var booklet = CommsTablet.Books.StationBooklet.Data;
            Check(booklet != null && booklet.layout == "Normal" && booklet.doubleTrackTotal == 114 && booklet.pages.Count == 8
                  && booklet.insert?.yardId == "H" && booklet.insert.after == booklet.insert.copyOf,
                "the booklet's drawing loads from the assembly: Normal, 8 pages changed, Steel Mill H added after the page it copies",
                booklet == null ? "missing" : $"{booklet.layout} {booklet.doubleTrackTotal} {booklet.pages.Count} {booklet.insert?.yardId}");

            var targets = CommsTablet.Books.DoubleTrackBooks.Targets().ToList();
            Check(targets.Count == 4 && targets.All(t => t.Method != null), "the methods the books are drawn through exist",
                string.Join(", ", targets.Where(t => t.Method == null).Select(t => t.Label)));
            Check(AccessTools.Field(typeof(ChapterSelector), "allChapters")?.FieldType == typeof(List<ChapterSelector.PageBookChapter>)
                  && AccessTools.Field(typeof(ChapterSelector.PageBookChapter), "startingPage") != null && AccessTools.Field(typeof(ChapterSelector.PageBookChapter), "endingPage") != null,
                "the booklet's chapters (the hump yard's page goes in Steel Mill's)");
            Check(AccessTools.Field(typeof(JunctionGeneratedDataRuntime), "junctionWorldGridSize")?.IsPublic == true
                  && AccessTools.Field(typeof(JunctionGeneratedDataRuntime), "junctionStationGridSize")?.IsPublic == true,
                "the level's own grids, unpatched (the touch area, and whether another mod re-laid the route map)");
            Check(typeof(Junction.JunctionData).IsValueType, "a switch's data is copied, not shared, when a touch cell is made for it");
            var patches = typeof(Main).Assembly.GetTypes().Where(t => t.Namespace == "CommsTablet.Books" && t.GetCustomAttributes<HarmonyPatch>().Any()).ToList();
            var unordered = patches.Where(t => !(t.GetCustomAttribute<HarmonyAfter>()?.info.after is string[] after
                                                 && new[] { "Interchanges", "DoubleTrack", "DoubleTrackMaps" }.All(after.Contains))).Select(t => t.Name).ToList();
            Check(patches.Count == 6 && unordered.Count == 0, "each of the books' 6 patches runs after Interchange Yards', Double Track's and Double Track Maps'",
                $"{patches.Count} patches; unordered: {string.Join(", ", unordered)}");
            Check(CommsTablet.Books.DoubleTrackBooks.DrawnBy(new[] { ("Interchanges", "Interchanges"), ("CommsTablet", "CommsTablet") }) == null
                  && CommsTablet.Books.DoubleTrackBooks.DrawnBy(new[] { ("Interchanges", "Interchanges"), ("DoubleTrackMaps", "DoubleTrackMaps") }) == "DoubleTrackMaps"
                  && CommsTablet.Books.DoubleTrackBooks.DrawnBy(new[] { ("someone", "DoubleTrack") }) == "DoubleTrack",
                "the tablet stands down for Double Track's or Double Track Maps' patches on the same methods, by owner or assembly, and not for others'");
            var info = Path.Combine(Path.GetDirectoryName(typeof(Main).Assembly.Location), "Info.json");
            var loadAfter = File.Exists(info) ? File.ReadAllText(info) : "";
            Check(new[] { "\"DoubleTrack\"", "\"DoubleTrackMaps\"", "\"Interchanges\"" }.All(loadAfter.Contains),
                "the tablet loads after Double Track, Double Track Maps and Interchange Yards (Info.json)");
            if (mods.Contains("DoubleTrack"))
            {
                var added = AccessTools.Field(AccessTools.TypeByName("DoubleTrack.AllTracksPatch"), "AddedJunctions");
                Check(added != null && added.IsStatic && added.FieldType == typeof(List<Junction>),
                    "Double Track 2.1.1's list of the switches it built (DoubleTrack.AllTracksPatch.AddedJunctions)");
                Check(CommsTablet.Books.BookSwitches.Loaded, "with Double Track's assembly, the maps find its list");
            }
            else
                Check(!CommsTablet.Books.BookSwitches.Loaded, "without Double Track, the maps find no list and leave the books alone");
        }

        private static void Optional(List<string> mods)
        {
            // #325: found by full name as Harmony finds them, a missing one without listing every type.
            foreach (var name in new[] { "Junction", "DV.CommsRadioController", "Multiplayer.Components.Networking.World.NetworkedItemManager",
                         "CCL.Importer.Types.CCL_CarVariant", "RealisticFiring.Api", "CarChanger.Game.ChangeManager", "DoubleTrack.AllTracksPatch" })
                Check(ModTypes.Find(name) == AccessTools.TypeByName(name), $"{name} is found, or not, as Harmony does", ModTypes.Find(name)?.FullName ?? "not here");
            Check(ModTypes.Find("SkinManagerMod.NoSuchType") == null, "a type of no assembly is not found");
            if (mods.Contains("Multiplayer"))
            {
                Check(AccessTools.TypeByName("Multiplayer.Components.Networking.World.NetworkedItemManager") is Type manager
                      && AccessTools.DeclaredMethod(manager, "BuildPrefabLookup") != null,
                    "Multiplayer's item lookup (tablet on clients)");
                MultiplayerSync();
            }
            if (mods.Contains("CCL.Importer"))
            {
                var handler = AccessTools.TypeByName("CCL.Importer.WorkTrains.WorkTrainPurchaseHandler");
                var variant = AccessTools.TypeByName("CCL.Importer.Types.CCL_CarVariant");
                Check(handler != null && variant != null && AccessTools.Method(handler, "SetAsSummoned", new[] { variant }) != null,
                    "Custom Car Loader's SetAsSummoned (first summon free)");
                // Binds a base-livery handler to CCL's Action<CCL_CarVariant>, then removes it.
                var heard = WorkTrains.Follow(_ => { });
                var unlocked = AccessTools.Field(handler, "LiveryUnlocked");
                var joined = heard != null && unlocked != null && ((Delegate)unlocked.GetValue(null))?.GetInvocationList().Contains(heard) == true;
                WorkTrains.Unfollow(heard);
                var left = ((Delegate)unlocked?.GetValue(null))?.GetInvocationList().Contains(heard) != true;
                Check(joined && left, "following Custom Car Loader's work-train purchases (LiveryUnlocked)");
            }
            // Rearranged's members are internal; with its assemblies given, each one the tablet calls must resolve.
            if (mods.Contains("RearrangedS282"))
                Check(RearrangedLink.S282Resolves, "Rearranged S282's members the Rearrange app calls",
                    string.Join(", ", RearrangedLink.Missing().Where(m => !m.StartsWith("S060"))));
            if (mods.Contains("RearrangedS060"))
                Check(RearrangedLink.S060Resolves, "Rearranged S060's members the Rearrange app calls",
                    string.Join(", ", RearrangedLink.Missing().Where(m => m.StartsWith("S060"))));
            if (mods.Contains("SkinManagerMod"))
            {
                var link = typeof(SkinManagerLink);
                var unresolved = new[] { "Provider", "Manager", "Theme", "Area", "ModMain", "Switcher", "SkinsForType", "ApplySkinMethod",
                        "CurrentSkin", "Supports", "ApplyToObject", "ApplyPaxInterior", "CclSubstitute", "Settings", "RadioSkinApplied" }
                    .Where(n => AccessTools.Field(link, n)?.GetValue(null) == null).ToList();
                Check(unresolved.Count == 0 && SkinManagerLink.Present, "Skin Manager's API the Paint page uses", string.Join(", ", unresolved));
                var settings = AccessTools.Property(AccessTools.TypeByName("SkinManagerMod.Main"), "Settings")?.PropertyType;
                Check(settings != null && AccessTools.Field(settings, "alwaysAllowRadioReskin")?.FieldType == typeof(bool),
                    "Skin Manager's alwaysAllowRadioReskin setting");
                var area = AccessTools.TypeByName("SkinManagerMod.PaintArea");
                Check(area != null && Convert.ToInt32(Enum.Parse(area, "Exterior")) == SkinManagerLink.Exterior
                      && Convert.ToInt32(Enum.Parse(area, "Interior")) == SkinManagerLink.Interior && Convert.ToInt32(Enum.Parse(area, "All")) == SkinManagerLink.All,
                    "Skin Manager's paint areas are the flags the tablet passes");
                var applied = AccessTools.Field(AccessTools.TypeByName("SkinManagerMod.CommsRadioSkinSwitcher"), "RadioSkinApplied");
                Check(applied != null && applied.IsStatic && typeof(Delegate).IsAssignableFrom(applied.FieldType)
                      && applied.FieldType.GetMethod("Invoke")?.GetParameters().Length == 3,
                    "Skin Manager's RadioSkinApplied (car, skin, area), raised for Custom Car Loader sets");
                var worn = AccessTools.Method(AccessTools.TypeByName("SkinManagerMod.SkinManager"), "GetCurrentCarSkin");
                Check(worn != null && worn.ReturnType == typeof(ValueTuple<string, string>), "Skin Manager's GetCurrentCarSkin returns (exterior, interior)");
            }
            CarChanger(mods);
            if (mods.Contains("RealisticFiring"))
            {
                var theirs = AccessTools.TypeByName("RealisticFiring.Items.FireIronLoading") is Type loading
                    ? AccessTools.DeclaredMethod(loading, "LoadPrefab") : null;
                Check(theirs != null && TabletLoading.IsLoader(theirs), "Realistic Firing's LoadPrefab is chained, not replaced");
            }
        }

        private static bool simClient;
        private static bool simFreshClient;
        private static bool simServer;
        private static bool simUseCalled;
        private static bool simStepCalled;
        private static bool simRestartCalled;
        private static bool simStartupOnUseCalled;
        private static bool simDamageOnUseCalled;
        private static readonly bool neverInvoke = false;

        private static bool FakeSessionRunning(out bool client, out bool server, bool forceRefresh, ref bool __result)
        {
            client = forceRefresh ? simFreshClient : simClient;
            server = simServer;
            __result = true;
            return false;
        }

        private static bool FakeCheatMode(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static bool FakeWorkTrainsSelling(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static bool FakeSummonAvailable(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static bool FakeRadioUse() { simUseCalled = true; return false; }
        private static bool FakeRadioStep() { simStepCalled = true; return false; }
        private static bool FakeRadioRestart() { simRestartCalled = true; return false; }
        private static bool FakeRadioSound() => false;
        private static bool FakeCanvasIsOn(ref bool __result) { __result = false; return false; }
        private static bool FakeStartupOnUse() { simStartupOnUseCalled = true; return false; }
        private static bool FakeDamageOnUse() { simDamageOnUseCalled = true; return false; }
        private static void EmptyItemPostfix() { }
        private static bool LoggingItemPrefix() { Console.Write(""); return true; }
        private static Exception FinalizerItemStub(Exception __exception) => __exception;
        private static void ReadOnlyStoragePostfix()
        {
            if (neverInvoke)
                _ = ((StorageController)null).GetAllStorageItems();
        }
        private static void AffirmativeDeliveryStub()
        {
            if (neverInvoke)
                ((StorageController)null).AddItemToWorldStorage((UnityEngine.GameObject)null);
        }

        private static T Alive<T>() where T : UnityEngine.Object
        {
            var value = (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
            AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(value, new IntPtr(1));
            return value;
        }

        private static void MultiplayerSync()
        {
            Check(Session.IsEmptyVoidIl(null) && Session.IsEmptyVoidIl(Array.Empty<byte>())
                  && Session.IsEmptyVoidIl(new byte[] { 0x2A })
                  && Session.IsEmptyVoidIl(new byte[] { 0x00, 0x2A })
                  && Session.IsEmptyVoidIl(new byte[] { 0x00, 0x00, 0x2A })
                  && !Session.IsEmptyVoidIl(new byte[] { 0x02, 0x2A }),
                "empty-void IL detection matches ret and any leading nops before ret alone");
            Check(TabletItem.CanGiveToPlayer(false, false) && TabletItem.CanGiveToPlayer(false, true)
                  && TabletItem.CanGiveToPlayer(true, false) && !TabletItem.CanGiveToPlayer(true, true),
                "GiveToPlayer allows guests when Multiplayer does not share items and defers to host when it does");

            // Starting kit honors the same host-only grant rule without discarding tablets already in the list.
            var saveData = new SaveGameData();
            saveData.SetString("Game_mode", "FreeRoam");
            var existingSpec = Alive<InventoryItemSpec>();
            var existingList = new List<DV.Items.StartingItems.StartingItem>
            {
                new DV.Items.StartingItems.StartingItem { item = existingSpec },
            };
            var emptyList = new List<DV.Items.StartingItems.StartingItem>();
            var blockedEmpty = TabletStartingItems.WithTabletOnce(saveData, emptyList, canGive: false);
            var blockedExisting = TabletStartingItems.WithTabletOnce(saveData, existingList, canGive: false);
            Check(blockedEmpty.Count == 0 && saveData.GetBool(TabletStartingItems.GivenKey) != true
                  && blockedExisting.Count == 1 && ReferenceEquals(blockedExisting[0].item, existingSpec),
                "starting kit does not grant a local tablet or set GivenKey when host item sharing is active, while preserving existing tablets");

            var clientType = AccessTools.TypeByName("Multiplayer.Networking.Managers.Client.NetworkClient");
            var handler = clientType != null ? AccessTools.Method(clientType, "OnCommonItemChangePacket") : null;
            Check(handler != null, "Multiplayer NetworkClient.OnCommonItemChangePacket resolves");
            if (handler != null)
            {
                var stock = Session.MultiplayerSharesItems;
                var harmony = new Harmony("CommsTablet.Check.ItemSync");
                try
                {
                    harmony.Patch(handler, postfix: new HarmonyMethod(typeof(Program), nameof(EmptyItemPostfix)));
                    var withEmptyPostfix = Session.MultiplayerSharesItems;
                    harmony.Patch(handler, prefix: new HarmonyMethod(typeof(Program), nameof(LoggingItemPrefix)));
                    var withLoggingPrefix = Session.MultiplayerSharesItems;
                    harmony.Patch(handler, finalizer: new HarmonyMethod(typeof(Program), nameof(FinalizerItemStub)));
                    var withFinalizer = Session.MultiplayerSharesItems;
                    harmony.Patch(handler, postfix: new HarmonyMethod(typeof(Program), nameof(ReadOnlyStoragePostfix)));
                    var withReadOnlyStorage = Session.MultiplayerSharesItems;
                    harmony.Patch(handler, postfix: new HarmonyMethod(typeof(Program), nameof(AffirmativeDeliveryStub)));
                    var withDelivery = Session.MultiplayerSharesItems;
                    harmony.UnpatchAll(harmony.Id);
                    var restored = Session.MultiplayerSharesItems;
                    Check(!stock && !withEmptyPostfix && !withLoggingPrefix && !withFinalizer && !withReadOnlyStorage && withDelivery && !restored,
                        "MultiplayerSharesItems stays false for empty/logging/finalizer/read-only-storage patches, becomes true only on affirmative item delivery, and restores on unpatch",
                        $"stock={stock} empty={withEmptyPostfix} log={withLoggingPrefix} fin={withFinalizer} readOnly={withReadOnlyStorage} delivery={withDelivery} restored={restored}");
                }
                finally
                {
                    harmony.UnpatchAll(harmony.Id);
                }
            }

            var pagesHarmony = new Harmony("CommsTablet.Check.MultiplayerPages");
            var canvasConcrete = AccessTools.TypeByName("DV.UI.CanvasController");
            var canvasType = canvasConcrete?.BaseType;
            var canvasSingleton = canvasType != null ? typeof(DV.Utils.SingletonBehaviour<>).MakeGenericType(canvasType) : null;
            var canvasField = canvasSingleton != null ? AccessTools.Field(canvasSingleton, "_instance") : null;
            var prevCanvas = canvasField?.GetValue(null);
            try
            {
                if (canvasField != null && canvasConcrete != null)
                {
                    var canvas = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(canvasConcrete);
                    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(canvas, new IntPtr(1));
                    canvasField.SetValue(null, canvas);
                    pagesHarmony.Patch(AccessTools.Method(canvasType, "IsOn", new[] { canvasType.GetGenericArguments()[0] }),
                        prefix: new HarmonyMethod(typeof(Program), nameof(FakeCanvasIsOn)));
                }
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(Session), "Running"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeSessionRunning)));
                pagesHarmony.Patch(AccessTools.PropertyGetter(typeof(Session), "CheatMode"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeCheatMode)));
                pagesHarmony.Patch(AccessTools.PropertyGetter(typeof(WorkTrains), "Selling"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeWorkTrainsSelling)));
                pagesHarmony.Patch(AccessTools.PropertyGetter(typeof(CommsTablet.Pages.SummonPage), "Available"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeSummonAvailable)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(TabletRadio), "Use"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeRadioUse)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(TabletRadio), "Step"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeRadioStep)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(TabletRadio), "Restart"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeRadioRestart)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(TabletRadio), "Sound"),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeRadioSound)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(CommsRadioStartup), nameof(CommsRadioStartup.OnUse)),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeStartupOnUse)));
                pagesHarmony.Patch(AccessTools.DeclaredMethod(typeof(CommsRadioDamage), nameof(CommsRadioDamage.OnUse)),
                    prefix: new HarmonyMethod(typeof(Program), nameof(FakeDamageOnUse)));

                var radio = Alive<TabletRadio>();
                AccessTools.PropertySetter(typeof(TabletRadio), nameof(TabletRadio.Startup)).Invoke(radio, new object[] { Alive<CommsRadioStartup>() });
                AccessTools.PropertySetter(typeof(TabletRadio), nameof(TabletRadio.Damage)).Invoke(radio, new object[] { Alive<CommsRadioDamage>() });
                var startup = new CommsTablet.Pages.StartupPage(radio);
                var damage = new CommsTablet.Pages.DamagePage(radio);
                var summon = new CommsTablet.Pages.SummonPage(radio);
                var buy = new CommsTablet.Pages.BuyPage(radio, summon);

                simClient = simFreshClient = false; simServer = false;
                var sp = startup.Available && damage.Available && buy.Available;
                simClient = simFreshClient = true; simServer = true;
                var host = startup.Available && damage.Available && buy.Available;
                simClient = simFreshClient = true; simServer = false;
                var guestHidden = !startup.Available && !damage.Available && !buy.Available;
                Check(sp && host && guestHidden,
                    "Startup, Damage, and Buy pages are hidden on multiplayer clients and available on hosts and single-player",
                    $"sp={sp} host={host} guestHidden={guestHidden}");

                // Stale cached single-player role while fresh lookup sees a newly connected multiplayer client.
                simClient = false; simFreshClient = true; simServer = false;
                var staleAvailable = startup.Available && damage.Available;
                var freshBlocked = !startup.CanUse && !damage.CanUse;
                var useMode = AccessTools.DeclaredMethod(typeof(TabletRadio), "UseMode");
                var currentProp = AccessTools.PropertySetter(typeof(TabletRadio), nameof(TabletRadio.Current));
                simStartupOnUseCalled = simDamageOnUseCalled = false;
                currentProp.Invoke(radio, new object[] { startup });
                useMode.Invoke(radio, null);
                currentProp.Invoke(radio, new object[] { damage });
                useMode.Invoke(radio, null);
                var stalePhysicalUseBlocked = !simStartupOnUseCalled && !simDamageOnUseCalled;
                Check(staleAvailable && freshBlocked && stalePhysicalUseBlocked,
                    "physical tablet UseMode blocks Startup and Damage via fresh client check even when cached Available is stale",
                    $"staleAvail={staleAvailable} freshBlocked={freshBlocked} startupUse={simStartupOnUseCalled} damageUse={simDamageOnUseCalled}");

                simUseCalled = simStepCalled = simRestartCalled = false;
                damage.Act(0);
                var damageBlockedOnGuest = !simUseCalled && !simStepCalled && !simRestartCalled;
                simClient = simFreshClient = false; simServer = false;
                damage.Act(0);
                var damageWorksOnSp = simUseCalled;
                Check(damageBlockedOnGuest && damageWorksOnSp,
                    "DamagePage.Act blocks execution on multiplayer clients while working in single-player");

                // Simulate choosing a livery and pressing Buy a second time while cached role is stale.
                var livery = Alive<DV.ThingTypes.TrainCarLivery>();
                var forSale = (List<DV.ThingTypes.TrainCarLivery>)AccessTools.Field(typeof(CommsTablet.Pages.BuyPage), "forSale").GetValue(buy);
                forSale.Add(livery);
                AccessTools.Field(typeof(CommsTablet.Pages.BuyPage), "chosen").SetValue(buy, livery);
                simClient = false; simFreshClient = true; simServer = false;
                buy.Press(0);
                var buyBlockedNotice = buy.Notice != null && buy.Notice.Contains("only the host")
                    && AccessTools.Field(typeof(CommsTablet.Pages.BuyPage), "chosen").GetValue(buy) == null;
                Check(buyBlockedNotice,
                    "BuyPage.Press blocks local purchase on multiplayer clients with a host-only notice even when cached role is stale",
                    buy.Notice);
            }
            finally
            {
                canvasField?.SetValue(null, prevCanvas);
                pagesHarmony.UnpatchAll(pagesHarmony.Id);
            }
        }
    }
}

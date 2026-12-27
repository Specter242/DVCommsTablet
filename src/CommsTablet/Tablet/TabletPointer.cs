using System;
using System.Reflection;
using DV.CabControls;
using DV.Interaction;
using DV.Utils;
using DV.VR;
using HarmonyLib;
using UnityEngine;

namespace CommsTablet.Tablet
{
    // Filter the final selection: the game can promote a distant button
    // to its parent item. Keep the actual hit so nothing behind it is picked.
    [HarmonyPatch(typeof(GrabberRaycasterDV), "GetRaycastedGrabHandler")]
    internal static class TabletPickup
    {
        private static void Postfix(Ray ray, ref AGrabHandler __result)
        {
            if (__result is GrabHandlerItem item && item.TryGetComponent<TabletScreen>(out var screen)
                && !item.GetComponent<TabletRadio>().Held && screen.ProtectsFromPickup(ray))
                __result = null;
        }
    }

    // Empty clicks normally ping nearby items. A miss on glass is silent.
    [HarmonyPatch(typeof(GrabberInteractionHandlerDV), "IdleStartInteraction")]
    internal static class TabletMiss
    {
        private static bool Prefix(IGrabberRaycaster ___raycaster, Grabber ___grabber)
        {
            if (___raycaster.CurrentlyRaycasted != null || !___raycaster.AnythingHit)
                return true;
            var screen = ___raycaster.CurrentlyHit.collider.GetComponentInParent<TabletScreen>();
            return screen == null || !screen.ProtectsFromPickup(___grabber.Cursor.GetRay());
        }
    }

    /// <summary>
    /// The VR pointer on the tablet (tracker #46; Jiitensha on Nexus, "Small
    /// buttons are impossible to click on"): the game's own telegrab beam,
    /// held on the grip with an empty hand, presses the cab button it points
    /// at with the trigger, and every tablet button is a cab button. The beam
    /// is a sphere cast 30 mm across, wider than the smallest plates (16 mm),
    /// so it takes whichever plate the sphere touches first. On the tablet the
    /// pointed button is chosen again here by the beam's center line: the
    /// plate where it meets the screen, and the beam's dot put on that point.
    /// <para>
    /// The tablet's buttons take the beam whether or not the difficulty
    /// allows VR remote driving: it is the player's own handheld screen. Off
    /// the tablet the beam is the game's, unchanged.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(TeleGrab), "UpdateTelegrabData")]
    internal static class TabletPointer
    {
        private static readonly MethodInfo SetData = AccessTools.PropertySetter(typeof(TeleGrab), nameof(TeleGrab.CurrentTelegrabData));
        private static readonly AccessTools.FieldRef<TelegrabbableInteractionTarget, TelegrabInteractionHandler> Handler =
            AccessTools.FieldRefAccess<TelegrabbableInteractionTarget, TelegrabInteractionHandler>("handler");
        private static readonly RaycastHit[] hits = new RaycastHit[128];
        private static readonly System.Collections.Generic.List<BoxCollider> boxes = new System.Collections.Generic.List<BoxCollider>();
        private static bool failed;

        private static void Postfix(TeleGrab __instance)
        {
            if (failed || SetData == null)
                return;
            try
            {
                Repoint(__instance);
            }
            catch (Exception e)
            {
                failed = true;
                Main.Mod?.Logger.LogException("The tablet's VR pointer failed; the beam is the game's alone for the rest of the session", e);
            }
        }

        private static void Repoint(TeleGrab grab)
        {
            var ray = new Ray(grab.transform.position, grab.transform.forward);
            var plate = PlateAt(ray, grab.maxDistance, out var hit);
            var data = grab.CurrentTelegrabData;
            var target = plate != null ? plate.GetComponent<TelegrabbableInteractionTarget>() : null;
            var control = plate != null ? plate.GetComponent<ControlImplBase>() : null;
            if (target == null || Handler(target) != null || (control != null && !control.InteractionAllowed))
            {
                // The wide stock beam can catch the case or an adjacent
                // button when the center line lands in a gap.
                var screen = data.PointedGameObject != null ? data.PointedGameObject.GetComponentInParent<TabletScreen>() : null;
                if (screen != null && screen.ProtectsFromPickup(ray))
                {
                    if (data.PointedTeleinteractable != null)
                        data.PointedTeleinteractable.SetHighlight(on: false);
                    if (data.PointedTelegrabbable != null)
                        data.PointedTelegrabbable.SetHighlight(on: false);
                    SetData.Invoke(grab, new object[] { TeleGrab.TelegrabData.Empty });
                }
                return;
            }
            if (BlockedBy(data.PointedGameObject, data.SphereCastHit.distance, plate, hit.distance))
                return;
            if (data.PointedTeleinteractable != null && data.PointedTeleinteractable != target)
                data.PointedTeleinteractable.SetHighlight(on: false);
            if (data.PointedTelegrabbable != null)
                data.PointedTelegrabbable.SetHighlight(on: false);
            target.SetHighlight(on: true);
            // The tablet itself is not offered for a pull while one of its buttons is pointed: the trigger is for the button.
            SetData.Invoke(grab, new object[] { new TeleGrab.TelegrabData(null, target, target.gameObject, hit) });
        }

        // At 60 degrees the wide beam can touch a neighboring button 46 mm
        // before its center reaches the glass. Only a separate object can
        // block the intended press and keep the game's original selection.
        internal static bool BlockedBy(GameObject pointed, float hitDistance, GameObject plate, float plateDistance)
        {
            const float slack = 0.03f;
            return pointed != null && hitDistance + slack < plateDistance
                && !pointed.transform.IsChildOf(plate.GetComponentInParent<TabletScreen>().transform);
        }

        /// <summary>
        /// The tablet button whose plate a ray meets the screen on, and that
        /// point as a hit: the screen of the nearest tablet button along the
        /// ray, the point where the ray crosses that screen, and the shown
        /// button whose plate holds it. Null between plates and off the
        /// tablet. The button is the object with the game's control on it.
        /// </summary>
        internal static GameObject PlateAt(Ray ray, float maxDistance, out RaycastHitDV hit)
        {
            hit = default;
            var count = Physics.RaycastNonAlloc(ray, hits, maxDistance, 1 << TabletItem.ControlLayer, QueryTriggerInteraction.Collide);
            TabletScreen screen = null;
            var first = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var s = hits[i].collider.GetComponentInParent<TabletScreen>();
                if (s != null && hits[i].distance < first)
                {
                    first = hits[i].distance;
                    screen = s;
                }
            }
            if (screen == null || Vector3.Dot(ray.direction, screen.transform.forward) <= 0f || !screen.PointOnScreen(ray, out var point, out var distance))
                return null;
            // Every shown button of that screen, not only the boxes the line crossed: slanted, it can
            // reach the screen just inside a plate's edge while crossing only its neighbor's box.
            screen.GetComponentsInChildren(false, boxes);
            foreach (var box in boxes)
            {
                if (!box.enabled || box.gameObject.layer != TabletItem.ControlLayer || !Holds(box, point))
                    continue;
                var button = box.GetComponentInParent<TabletButton>();
                if (button == null || button.GetComponentInParent<TabletScreen>() != screen)
                    continue;
                hit = new RaycastHitDV(box, point, -screen.transform.forward, distance);
                return button.gameObject;
            }
            return null;
        }

        /// <summary>Whether a point lies over a button's plate: inside its box across, at any depth.</summary>
        internal static bool Holds(BoxCollider box, Vector3 world)
        {
            var local = box.transform.InverseTransformPoint(world) - box.center;
            return Mathf.Abs(local.x) <= box.size.x * 0.5f && Mathf.Abs(local.y) <= box.size.y * 0.5f;
        }
    }
}

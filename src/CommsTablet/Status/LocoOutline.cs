using System;
using System.Collections.Generic;
using UnityEngine;

namespace CommsTablet.Status
{
 internal sealed class LocoOutline
    {
        internal struct Axle
        {
            internal float Z, Radius;
            /// <summary>Which bogie of the car it is in; axles in a bogie of two or more get a frame.</summary>
            internal int Bogie;
            /// <summary>Joined to the next axle by a coupling rod.</summary>
            internal bool RodToNext;
        }

        /// <summary>The body's ends along the car and its roof above the rail.</summary>
        internal float Front, Rear, Top;
        /// <summary>The cab's ends, from its windows; NaN when it has none found.</summary>
        internal float CabFront = float.NaN, CabRear = float.NaN;
        /// <summary>A low deck behind the cab (the DM1U's bed): its height, NaN without one.</summary>
        internal float BedTop = float.NaN;
        internal readonly List<Axle> Axles = new List<Axle>();
        /// <summary>Measured from the model; false for the stand-in.</summary>
        internal bool Measured;

        internal float Length => Front - Rear;
        internal bool HasCab => !float.IsNaN(CabFront);
        internal float MaxRadius
        {
            get
            {
                var r = 0f;
                foreach (var a in Axles)
                    r = Mathf.Max(r, a.Radius);
                return r;
            }
        }

        private static readonly Dictionary<string, LocoOutline> measured = new Dictionary<string, LocoOutline>();
        private static readonly Dictionary<TrainCar, (float At, LocoOutline Outline)> standIns = new Dictionary<TrainCar, (float, LocoOutline)>();

        internal static void Forget()
        {
            standIns.Clear();
        }

        internal static LocoOutline Of(TrainCar car)
        {
            if (car == null)
                return null;
            var key = car.carLivery != null ? car.carLivery.id : car.name;
            if (measured.TryGetValue(key, out var o))
                return o;
            if (standIns.TryGetValue(car, out var s) && Time.unscaledTime - s.At < 10f)
                return s.Outline;
            o = Measure(car);
            if (o.Measured)
                measured[key] = o;
            else
                standIns[car] = (Time.unscaledTime, o);
            return o;
        }

        private static bool Skip(string name)
            => name.Contains("lod1") || name.Contains("lod2") || name.Contains("lod3") || name.Contains("lod4") || name.Contains("glare")
               || name.Contains("buffer") || name.Contains("bogie") || name.Contains("wheel") || name.Contains("axle") || name.Contains("stems")
               || name.Contains("plate") || name.Contains("text") || name.Contains("collider") || name.Contains("shadow");

        private static LocoOutline Measure(TrainCar car)
        {
            var o = new LocoOutline();
            var t = car.transform;
            var length = car.InterCouplerDistance > 1f ? car.InterCouplerDistance : 10f;
            // The body: the largest piece of the model at least half the car's length.
            var wheels = new List<(float Z, float Radius)>();
            var rods = new List<(float From, float To)>();
            Bounds? body = null;
            var bodySize = 0f;
            Bounds? windows = null;
            Bounds? bed = null;
            foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null)
                    continue;
                var name = mf.name.ToLowerInvariant();
                var b = Local(t, mf.transform, mesh.bounds);
                if (b.size.z > 40f || b.center.z < -length || b.center.z > length)
                    continue; // effects parked far away (the wheel-slip sparks)
                if (name.Contains("wheel") && !name.Contains("lod1") && !name.Contains("lod2") && !name.Contains("lod3"))
                {
                    if (name.Contains("connect"))
                        rods.Add((b.min.z, b.max.z));
                    else if (b.size.y > 0.4f && b.size.y < 2.4f)
                        wheels.Add((b.center.z, b.size.y / 2));
                    continue;
                }
                if (name.Contains("window") && !Skip(name.Replace("window", "")))
                {
                    windows = windows.HasValue ? Union(windows.Value, b) : b;
                    continue;
                }
                if (name.Contains("bed") && !Skip(name))
                {
                    bed = b;
                    continue;
                }
                if (Skip(name) || b.size.z < length * 0.5f)
                    continue;
                var size = b.size.z * b.size.y;
                if (size > bodySize)
                {
                    bodySize = size;
                    body = b;
                }
            }
            if (body.HasValue)
            {
                o.Front = body.Value.max.z;
                o.Rear = body.Value.min.z;
                o.Top = body.Value.max.y;
                o.Measured = true;
            }
            else
            {
                o.Front = length / 2 - 0.4f;
                o.Rear = -length / 2 + 0.4f;
                o.Top = 4f;
            }
            if (windows.HasValue && windows.Value.size.z < o.Length * 0.8f)
            {
                o.CabFront = windows.Value.max.z + 0.15f;
                o.CabRear = windows.Value.min.z - 0.15f;
            }
            if (bed.HasValue && bed.Value.size.z > o.Length * 0.3f)
                o.BedTop = bed.Value.max.y;

            // The axles from the bogies, each as big as its wheel.
            var bogies = car.Bogies;
            if (bogies != null)
                for (var k = 0; k < bogies.Length; k++)
                {
                    var axles = bogies[k] != null ? bogies[k].Axles : null;
                    if (axles == null)
                        continue;
                    foreach (var a in axles)
                    {
                        if (a == null || a.transform == null)
                            continue;
                        var p = t.InverseTransformPoint(a.transform.position);
                        var radius = p.y;
                        foreach (var w in wheels)
                            if (Mathf.Abs(w.Z - p.z) < 0.3f)
                                radius = w.Radius;
                        if (radius < 0.2f)
                            radius = 0.5f;
                        o.Axles.Add(new Axle { Z = p.z, Radius = radius, Bogie = k });
                    }
                }
            if (o.Axles.Count == 0)
            {
                o.Measured = false;
                o.Axles.Add(new Axle { Z = o.Front - o.Length * 0.25f, Radius = 0.5f, Bogie = 0 });
                o.Axles.Add(new Axle { Z = o.Rear + o.Length * 0.25f, Radius = 0.5f, Bogie = 1 });
            }
            // Front first.
            o.Axles.Sort((a, b) => b.Z.CompareTo(a.Z));
            // Coupling rods join neighbouring big wheels under a rod in the model.
            if (rods.Count > 0)
            {
                var big = o.MaxRadius * 0.9f;
                for (var k = 0; k + 1 < o.Axles.Count; k++)
                {
                    var a = o.Axles[k];
                    var b = o.Axles[k + 1];
                    if (a.Radius >= big && b.Radius >= big && a.Z - b.Z < 2.4f && Under(rods, a.Z, b.Z))
                    {
                        a.RodToNext = true;
                        o.Axles[k] = a;
                    }
                }
            }
            return o;
        }

        private static bool Under(List<(float From, float To)> rods, float a, float b)
        {
            foreach (var r in rods)
                if (r.From - 0.8f <= Mathf.Min(a, b) && r.To + 0.8f >= Mathf.Max(a, b))
                    return true;
            return false;
        }

        /// <summary>A mesh's bounds in the car's frame.</summary>
        private static Bounds Local(Transform car, Transform part, Bounds mesh)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? mesh.min.x : mesh.max.x, (i & 2) == 0 ? mesh.min.y : mesh.max.y, (i & 4) == 0 ? mesh.min.z : mesh.max.z);
                var p = car.InverseTransformPoint(part.TransformPoint(corner));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private static Bounds Union(Bounds a, Bounds b)
        {
            a.Encapsulate(b);
            return a;
        }

#if !PUBLIC_RELEASE
        internal string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Measured ? "measured" : "stand-in");
            sb.Append($" body {Rear:F2}..{Front:F2} top {Top:F2}");
            if (HasCab)
                sb.Append($" cab {CabRear:F2}..{CabFront:F2}");
            if (!float.IsNaN(BedTop))
                sb.Append($" bed {BedTop:F2}");
            sb.Append(" axles");
            foreach (var a in Axles)
                sb.Append($" {a.Z:F2}/r{a.Radius:F2}/b{a.Bogie}{(a.RodToNext ? "=" : "")}");
            return sb.ToString();
        }
#endif
    }
}

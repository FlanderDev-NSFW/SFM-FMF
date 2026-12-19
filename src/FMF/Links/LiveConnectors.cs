using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Logic.Core;
using FMF.Logic.Links;
using RestraintHub;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>A connector that is there now: its rule data and where it is (a transform + offset, or a fixed world point).</summary>
    internal sealed class LiveConnector
    {
        public ConnectorInfo Info;
        public Transform Bone;
        public Vector3 Offset;
        public bool HasFixed;
        public Vector3 Fixed;
        /// <summary>The hub's connector it comes from (null: pack / game item data, map objects).</summary>
        public Connector Api;

        public bool Valid => HasFixed || Bone != null;
        public Vector3 Position => HasFixed ? Fixed : Bone.TransformPoint(Offset);
    }

    /// <summary>
    /// Every connector there is now (docs/plans/FMF-Connectors.md): on her - worn hub wearables, garments and clothing items (packs'
    /// <c>connectors</c>, FMF's data for the game's collars) - and in the world - each shown placed object of a placeable with
    /// connectors. Map objects (poles, railings) are not listed: they exist as link ends only (<see cref="MapAnchors"/>).
    /// Rebuilt at most every 0.2 s or when asked; positions are read live.
    /// </summary>
    internal static class LiveConnectors
    {
        private static readonly List<LiveConnector> _all = new List<LiveConnector>();
        private static readonly Dictionary<string, LiveConnector> _byKey = new Dictionary<string, LiveConnector>(StringComparer.Ordinal);
        private static float _next;
        private static IntPtr _avatar;
        private static readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<LiveConnector> All { get { Refresh(false); return _all; } }

        public static void Invalidate() => _next = 0f;

        /// <summary>The connector with <paramref name="key"/> now, or null. Map keys on the current map resolve to a fixed point.</summary>
        public static LiveConnector Find(string key)
        {
            Refresh(false);
            if (_byKey.TryGetValue(key, out var c) && c.Valid) return c;
            if (ConnectorKey.KindOf(key) == "map") return MapAnchors.Resolve(key);
            return null;
        }

        public static void Refresh(bool now)
        {
            if (!now && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.2f;
            _all.Clear();
            _byKey.Clear();
            try { Gather(); }
            catch (Exception e) { Plugin.Fail("link connectors", e); }
            foreach (var c in _all) _byKey[c.Info.Key] = c;
        }

        private static void Gather()
        {
            if (PlayerController.Instance == null) return;
            foreach (var w in Hub.Wearables)
            {
                if (w.Connectors == null || w.Connectors.Count == 0 || !w.Worn) continue;
                foreach (var c in w.Connectors)
                {
                    if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                    Transform bone = Safe(c.Bone);
                    if (bone == null) continue;
                    Add(new LiveConnector { Api = c, Bone = bone, Offset = c.Offset, Info = Body(ConnectorKey.Worn(w.Id, c.Id), c.Name(w), c.Pull, c.Capacity) });
                }
            }
            foreach (var g in Hub.RegisteredGarments)
            {
                if (g.Connectors == null || g.Connectors.Count == 0 || !g.Shown) continue;
                foreach (var c in g.Connectors)
                {
                    if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                    Transform bone = c.Bone == null ? g.BodyObject : Safe(c.Bone);
                    if (bone == null) continue;
                    string name = c.Label == null ? (g.Name + " " + c.Id) : c.Name(null);
                    Add(new LiveConnector { Api = c, Bone = bone, Offset = c.Offset, Info = Body(ConnectorKey.Cloth(g.Id, c.Id), name, c.Pull, c.Capacity) });
                }
            }
            foreach (var item in Items.Registry.Query(ItemKind.Clothing))
            {
                var defs = item.Connectors.Count > 0 ? item.Connectors : GameConnectors.For(item);
                if (defs.Count == 0 || !Ui.Clothes.IsWorn(item)) continue;
                foreach (var d in defs)
                {
                    Transform bone = HerBone(d.Bone);
                    if (bone == null) continue;
                    string name = d.Name.Length > 0 ? d.Name : item.Name + " " + d.Id;
                    Add(new LiveConnector { Bone = bone, Offset = new Vector3(d.X, d.Y, d.Z), Info = Body(ConnectorKey.Cloth(item.Id, d.Id), name, d.Pull, d.Capacity) });
                }
            }
            foreach (var p in Hub.Placeables)
            {
                if (p.Connectors == null || p.Connectors.Count == 0) continue;
                foreach (var placed in p.Here)
                {
                    if (placed.Root == null) continue;
                    var pos = placed.Position;
                    foreach (var c in p.Connectors)
                    {
                        if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                        Add(new LiveConnector
                        {
                            Api = c, Bone = placed.Root, Offset = c.Offset,
                            Info = new ConnectorInfo
                            {
                                Key = ConnectorKey.Placed(p.Id, placed.Stage, pos.x, pos.y, pos.z, c.Id), Name = c.Name(p), OnBody = false,
                                Pull = PullEffect.None, Capacity = Math.Max(1, c.Capacity), Stage = placed.Stage,
                            },
                        });
                    }
                }
            }
        }

        private static void Add(LiveConnector c)
        {
            if (_byKey.ContainsKey(c.Info.Key)) return;
            _all.Add(c);
            _byKey[c.Info.Key] = c;
        }

        private static ConnectorInfo Body(string key, string name, ConnectorPull pull, int capacity) =>
            Body(key, name, (PullEffect)(int)pull, capacity);

        private static ConnectorInfo Body(string key, string name, PullEffect pull, int capacity) =>
            new ConnectorInfo { Key = key, Name = name, OnBody = true, Pull = pull, Capacity = Math.Max(1, capacity) };

        private static Transform Safe(Func<Transform> f)
        {
            if (f == null) return null;
            try { return f(); }
            catch (Exception) { return null; }
        }

        /// <summary>One of her bones by its transform name (Hips, Neck, Hand_L ...; the names in HerSkeleton), found once per avatar.</summary>
        public static Transform HerBone(string name)
        {
            if (string.Equals(name, "Nipple_L", StringComparison.OrdinalIgnoreCase)) return HerBreasts.Nipple(0);
            if (string.Equals(name, "Nipple_R", StringComparison.OrdinalIgnoreCase)) return HerBreasts.Nipple(1);
            var anim = PlayerController.Instance?.Pca?.Animator;
            if (anim == null || string.IsNullOrEmpty(name)) return null;
            if (anim.Pointer != _avatar) { _avatar = anim.Pointer; _bones.Clear(); }
            if (_bones.TryGetValue(name, out var t) && t != null) return t;
            // From her skeleton's root: costume parts under the avatar may carry bones of the same names.
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            t = FindDeep(hips != null ? hips : anim.transform, name);
            _bones[name] = t;
            return t;
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }
    }
}

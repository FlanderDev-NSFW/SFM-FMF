using System;
using System.Globalization;
using System.Linq;
using FMF.Logic.Links;
using RestraintHub;
using LinkKind = FMF.Logic.Links.LinkKind;

namespace FMF.Links
{
    /// <summary>Diagnostics for the bridge (<c>game call FMF.Links.LinkDebug ...</c>, --allow-invoke): equip, place, hook, list.</summary>
    public static class LinkDebug
    {
        public static string Unequip(string itemId)
        {
            var item = Items.Registry.Get(itemId);
            return item == null ? "no item " + itemId : Ui.Clothes.Set(item, false) ?? "took off " + item.Id;
        }

        private static readonly System.Collections.Generic.HashSet<IntPtr> _snap = new System.Collections.Generic.HashSet<IntPtr>();

        /// <summary>Remembers the shown renderers; <see cref="Front"/> then reports only new ones.</summary>
        public static string Snap()
        {
            _snap.Clear();
            var anim = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance?.Pca?.Animator;
            if (anim == null) return "no avatar";
            foreach (var r in anim.GetComponentsInChildren<UnityEngine.Renderer>(false))
                if (r.enabled && r.gameObject.activeInHierarchy) _snap.Add(r.Pointer);
            return _snap.Count + " shown";
        }

        public static string PutOn(string id)
        {
            var w = Hub.Wearables.FirstOrDefault(x => x.Id == id);
            return w == null ? "no wearable " + id : w.PutOn?.Invoke() ?? "putting on " + id;
        }

        public static string TakeOff(string id)
        {
            var w = Hub.Wearables.FirstOrDefault(x => x.Id == id);
            if (w == null) return "no wearable " + id;
            w.TakeOff?.Invoke();
            return "taking off " + id;
        }

        /// <summary>The object <paramref name="root"/> and its children (to <paramref name="depth"/>), each with its position, relative
        /// to her (right, up, forward from her root, m).</summary>
        public static string Parts(string root, int depth)
        {
            var go = UnityEngine.GameObject.Find(root);
            var her = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance?.transform;
            if (go == null || her == null) return "no " + root;
            var sb = new System.Text.StringBuilder("parts of " + root + " (her right, up, forward):");
            void Walk(UnityEngine.Transform t, int d, string indent)
            {
                var rel = her.InverseTransformPoint(t.position);
                sb.Append("\n" + indent + t.name + (t.gameObject.activeInHierarchy ? "" : " [off]") + "  " + F(rel.x) + "," + F(rel.y) + "," + F(rel.z));
                if (d <= 0) return;
                for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), d - 1, indent + "  ");
            }
            Walk(go.transform, depth, "  ");
            return Log(sb.ToString());
        }

        /// <summary>Opens the game's fast travel panel (as the TAB menu does, without its checks) - to test the travel guard.</summary>
        public static string OpenFastTravel()
        {
            ExposureUnnoticed2.ObjectUI.FastTravelPanel.FastTravelPanelView.Open((Il2CppSystem.Action)(System.Action)(() => Plugin.Logger.LogInfo("[links-debug] fast travel panel closed")));
            return "opening";
        }

        public static string ClearSnap() { _snap.Clear(); return "cleared"; }

        public static string Equip(string itemId)
        {
            var item = Items.Registry.Get(itemId);
            return item == null ? "no item " + itemId : Ui.Clothes.Set(item, true) ?? "equipped " + item.Id;
        }

        public static string Place(string placeableId)
        {
            var p = Hub.Placeables.FirstOrDefault(x => x.Id == placeableId);
            return p == null ? "no placeable " + placeableId : Placements.Place(p) ?? "placed " + p.Id;
        }

        public static string Hook(string a, string b, string kind, float metres)
        {
            if (!Enum.TryParse(kind, true, out LinkKind k)) k = LinkKind.Chain;
            return LinkSystem.Hook(a, b, k, metres, "debug") ?? "hooked";
        }

        public static string Unhook(string a, string b) => LinkSystem.Unhook(a, b, "debug") ? "unhooked" : "no such link";

        public static string Length(string a, string b, float metres) => LinkSystem.SetLength(a, b, metres) ? "set" : "no such link";

        /// <summary>Link <paramref name="i"/>'s joints (every <paramref name="every"/>th, m), and how deep each is in her body shapes.</summary>
        public static string Joints(int i, int every)
        {
            var c = LinkSystem.ChainAt(i);
            if (c == null) return "no link " + i;
            var sb = new System.Text.StringBuilder("joints " + c.Count + " stretch " + F(c.Stretch) + ":");
            for (int k = 0; k < c.Count; k += Math.Max(1, every))
            {
                var p = c.Joint(k);
                float deepest = 0f;
                int shape = -1;
                for (int s = 0; s < LinkSystem.BodyShapes.Count; s++)
                {
                    float d = LinkSystem.BodyShapes[s].Depth(p, 0f, out _);
                    if (d > deepest) { deepest = d; shape = s; }
                }
                sb.Append(" [" + k + "] " + F(p.X) + "," + F(p.Y) + "," + F(p.Z) + (shape >= 0 ? " IN#" + shape + " " + F(deepest) : ""));
            }
            Plugin.Logger.LogInfo("[links-debug] " + sb);
            return "in the log ([links-debug])";
        }

        /// <summary>Her body shapes for the chains.</summary>
        public static string Body => Log(string.Join(" | ", LinkSystem.BodyShapes.Select((b, i) =>
            "#" + i + " " + b.Shape + " " + F(b.A.X) + "," + F(b.A.Y) + "," + F(b.A.Z) + " - " + F(b.B.X) + "," + F(b.B.Y) + "," + F(b.B.Z) + " r " + F(b.Radius))));

        private static string Log(string s)
        {
            Plugin.Logger.LogInfo("[links-debug] " + s);
            return "in the log ([links-debug])";
        }

        private static string F(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        /// <summary>Link mode: turn the free camera to a connector (key) or a point "x,y,z", optionally from "x,y,z".</summary>
        public static string Aim(string target, string from)
        {
            UnityEngine.Vector3 at;
            if (!Point(target, out at))
            {
                var c = LiveConnectors.Find(target);
                if (c == null) return "no point " + target;
                at = c.Position;
            }
            UnityEngine.Vector3? f = Point(from, out var fp) ? fp : (UnityEngine.Vector3?)null;
            Ui.LinkMode.LookAt(at, f);
            return "aiming at " + at + " - " + Ui.LinkMode.Status;
        }

        private static bool Point(string s, out UnityEngine.Vector3 p)
        {
            p = default;
            var parts = (s ?? "").Split(',');
            if (parts.Length != 3) return false;
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) return false;
            p = new UnityEngine.Vector3(x, y, z);
            return true;
        }

        /// <summary>FMF's item list (<c>Items.List</c>) written to the log, one per line.</summary>
        public static string LogItems(string what) => Log("\n" + Items.List(what).Replace("; ", "\n").Replace(" | ", "\n"));

        /// <summary>For the game clothes' connectors: every shown renderer near <paramref name="bone"/> (within <paramref name="radius"/>
        /// m, her body and head left out), its front-most point (along her facing) at its middle height, in the bone's coordinates
        /// and in the world. Vertices from the mesh (baked when skinned), else its bounds.</summary>
        public static string Front(string bone, float radius)
        {
            var b = LiveConnectors.HerBone(bone);
            var anim = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance?.Pca?.Animator;
            if (b == null || anim == null) return "no bone " + bone;
            var hips = anim.GetBoneTransform(UnityEngine.HumanBodyBones.Hips);
            var fwd = UnityEngine.Vector3.ProjectOnPlane(hips.forward, UnityEngine.Vector3.up).normalized;
            var sb = new System.Text.StringBuilder("front of parts near " + bone + " (her forward " + fwd + "):");
            foreach (var r in anim.GetComponentsInChildren<UnityEngine.Renderer>(false))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || _snap.Contains(r.Pointer)) continue;
                string n = r.name;
                if (n.StartsWith("Selestia_body") || n.StartsWith("Selestia_head") || n.Contains("hair") || n.Contains("Hair") || n.Contains("eye") || n.Contains("Eye")) continue;
                bool skinned = r.TryCast<UnityEngine.SkinnedMeshRenderer>() != null;
                if (!skinned && UnityEngine.Vector3.Distance(r.bounds.center, b.position) > radius) continue;
                UnityEngine.Vector3[] world = null;
                try
                {
                    var mesh = new UnityEngine.Mesh();
                    var sk = r.TryCast<UnityEngine.SkinnedMeshRenderer>();
                    if (sk != null) { sk.BakeMesh(mesh, true); }
                    else
                    {
                        var mf = r.GetComponent<UnityEngine.MeshFilter>();
                        if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable) mesh = mf.sharedMesh;
                        else mesh = null;
                    }
                    if (mesh != null)
                    {
                        var v = mesh.vertices;
                        world = new UnityEngine.Vector3[v.Length];
                        var t = r.transform;
                        for (int i = 0; i < v.Length; i++)
                            world[i] = sk != null ? t.position + t.rotation * UnityEngine.Vector3.Scale(t.lossyScale, v[i]) : t.TransformPoint(v[i]);
                    }
                }
                catch (Exception e) { sb.Append(" [" + n + ": " + e.Message + "]"); }
                if (skinned)
                {
                    if (world == null || world.Length == 0) continue;
                    var centre = UnityEngine.Vector3.zero;
                    foreach (var w in world) centre += w;
                    centre /= world.Length;
                    if (UnityEngine.Vector3.Distance(centre, b.position) > radius) continue;
                }
                UnityEngine.Vector3 front;
                string how;
                if (world != null && world.Length > 0)
                {
                    float lo = world.Min(p => p.y), hi = world.Max(p => p.y), mid = (lo + hi) / 2f, band = Math.Max(0.006f, (hi - lo) * 0.2f);
                    var near = world.Where(p => Math.Abs(p.y - mid) <= band).ToArray();
                    front = near.OrderByDescending(p => UnityEngine.Vector3.Dot(p, fwd)).First();
                    how = world.Length + " verts, height " + F(hi - lo);
                }
                else
                {
                    // The mesh's own bounds as an ellipsoid; the point on it along her forward, at its centre's height.
                    var mf = r.GetComponent<UnityEngine.MeshFilter>();
                    var t = r.transform;
                    if (mf != null && mf.sharedMesh != null)
                    {
                        var lb = mf.sharedMesh.bounds;
                        var d = t.InverseTransformDirection(fwd);
                        var e = lb.extents;
                        float k = (float)(1.0 / Math.Sqrt(Sq(d.x / Math.Max(e.x, 1e-4f)) + Sq(d.y / Math.Max(e.y, 1e-4f)) + Sq(d.z / Math.Max(e.z, 1e-4f))));
                        front = t.TransformPoint(lb.center + d * k);
                        how = "mesh bounds " + F(e.x * 2) + " x " + F(e.y * 2) + " x " + F(e.z * 2);
                    }
                    else
                    {
                        var bb = r.bounds;
                        front = bb.center + fwd * UnityEngine.Vector3.Dot(bb.extents, new UnityEngine.Vector3(Math.Abs(fwd.x), Math.Abs(fwd.y), Math.Abs(fwd.z)));
                        how = "bounds";
                    }
                }
                var local = b.InverseTransformPoint(front + fwd * 0.008f);
                sb.Append("\n  " + Path(r.transform, anim.transform) + " (" + how + "): front " + F(front.x) + "," + F(front.y) + "," + F(front.z) +
                          " -> " + bone + " local (+8 mm out) " + F(local.x) + "," + F(local.y) + "," + F(local.z) + " bone scale " + b.lossyScale);
            }
            return Log(sb.ToString());
        }

        private static double Sq(float v) => (double)v * v;

        private static string Path(UnityEngine.Transform t, UnityEngine.Transform root)
        {
            string p = t.name;
            for (var x = t.parent; x != null && x != root; x = x.parent) p = x.name + "/" + p;
            return p.Length > 90 ? "..." + p.Substring(p.Length - 90) : p;
        }

        /// <summary>The first renderer's material under the object named <paramref name="name"/>: shader and toon values.</summary>
        public static string Material(string name)
        {
            var go = UnityEngine.GameObject.Find(name);
            if (go == null)
                foreach (var t in UnityEngine.Object.FindObjectsOfType<UnityEngine.Transform>())
                    if (t.name == name) { go = t.gameObject; break; }
            var r = go == null ? null : go.GetComponentInChildren<UnityEngine.Renderer>();
            if (r == null) return "no renderer under " + name;
            var m = r.sharedMaterial;
            var sb = new System.Text.StringBuilder(m.name + " shader " + m.shader.name + " queue " + m.renderQueue + " keywords " + string.Join(",", m.shaderKeywords));
            foreach (string p in new[] { "_BaseColor", "_Color", "_1st_ShadeColor", "_2nd_ShadeColor", "_Outline_Color", "_HighColor", "_RimLightColor", "_Emissive_Color" })
                if (m.HasProperty(p)) sb.Append(" " + p + "=" + m.GetColor(p));
            foreach (string p in new[] { "_Outline_Width", "_Offset_Z", "_HighColor_Power", "_RimLight", "_BaseColor_Step", "_ShadeColor_Step", "_Is_LightColor_Base", "_Unlit_Intensity", "_Farthest_Distance", "_Nearest_Distance", "_Outline_Sampler" })
                if (m.HasProperty(p)) sb.Append(" " + p + "=" + F(m.GetFloat(p)));
            var sh = m.shader;
            for (int i = 0; i < sh.GetPropertyCount(); i++)
            {
                string p = sh.GetPropertyName(i);
                var type = sh.GetPropertyType(i);
                if (type == UnityEngine.Rendering.ShaderPropertyType.Float || type == UnityEngine.Rendering.ShaderPropertyType.Range) sb.Append(" " + p + "=" + F(m.GetFloat(p)));
                else if (type == UnityEngine.Rendering.ShaderPropertyType.Color) sb.Append(" " + p + "=" + m.GetColor(p));
                else if (type == UnityEngine.Rendering.ShaderPropertyType.Texture) { var tex = m.GetTexture(p); sb.Append(" " + p + "=" + (tex == null ? "-" : tex.name)); }
            }
            return Log(sb.ToString());
        }

        public static string LogConnectors() => Log(Connectors.Replace(" | ", "\n"));

        /// <summary>Poles and railings around her: rays every 5 degrees at 0.6, 1.0 and 1.4 m height, up to
        /// <paramref name="metres"/>; each collider that passes <see cref="MapAnchors.Check"/> once, with its hit point and size.</summary>
        public static string MapScan(float metres)
        {
            var player = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance;
            if (player == null) return "no player";
            var seen = new System.Collections.Generic.HashSet<IntPtr>();
            var sb = new System.Text.StringBuilder("poles and railings within " + metres + " m:");
            int found = 0, refused = 0;
            foreach (float h in new[] { 0.6f, 1.0f, 1.4f })
                for (int a = 0; a < 360; a += 5)
                {
                    var dir = UnityEngine.Quaternion.Euler(0f, a, 0f) * UnityEngine.Vector3.forward;
                    var from = player.transform.position + UnityEngine.Vector3.up * h;
                    if (!UnityEngine.Physics.Raycast(from, dir, out var hit, metres, MapAnchors.Mask, UnityEngine.QueryTriggerInteraction.Ignore)) continue;
                    if (hit.collider == null || hit.collider.transform.IsChildOf(player.transform) || !seen.Add(hit.collider.Pointer)) continue;
                    string why = MapAnchors.Check(hit);
                    if (why != null) { refused++; continue; }
                    found++;
                    var p = hit.point;
                    sb.Append("\n  " + hit.collider.name + " [" + hit.collider.GetIl2CppType().Name + "] at " + F(p.x) + "," + F(p.y) + "," + F(p.z) + " size " + hit.collider.bounds.size + " (" + F(hit.distance) + " m)");
                }
            sb.Append("\n  " + found + " found, " + refused + " other colliders refused");
            return Log(sb.ToString());
        }

        /// <summary>Every collider of the map, tried from above its top (a ray down onto it): which would count as a pole or railing,
        /// grouped by name (digits and LOD suffixes dropped) - to look for false ones.</summary>
        public static string MapCensus()
        {
            var all = UnityEngine.Object.FindObjectsOfType<UnityEngine.Collider>();
            var player = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance;
            var groups = new System.Collections.Generic.SortedDictionary<string, int>();
            var refusedWhy = new System.Collections.Generic.SortedDictionary<string, int>();
            int tried = 0, ok = 0;
            foreach (var c in all)
            {
                if (c == null || !c.enabled || player != null && c.transform.IsChildOf(player.transform)) continue;
                var b = c.bounds;
                var from = new UnityEngine.Vector3(b.center.x, b.max.y + 0.3f, b.center.z);
                tried++;
                var hits = UnityEngine.Physics.RaycastAll(from, UnityEngine.Vector3.down, 0.6f, MapAnchors.Mask, UnityEngine.QueryTriggerInteraction.Ignore);
                foreach (var h in hits)
                {
                    if (h.collider == null || h.collider.Pointer != c.Pointer) continue;
                    string why = MapAnchors.Check(h);
                    if (why != null && !why.StartsWith("aim lower")) { refusedWhy[why] = refusedWhy.TryGetValue(why, out var m) ? m + 1 : 1; break; }
                    ok++;
                    string name = System.Text.RegularExpressions.Regex.Replace((c.transform.parent == null ? "" : c.transform.parent.name + "/") + c.name, @"(_LOD\d+|[ _]?\(\d+\)|\d+)", "");
                    groups[name] = groups.TryGetValue(name, out var n) ? n + 1 : 1;
                    break;
                }
            }
            var sb = new System.Text.StringBuilder("map census: " + ok + " of " + tried + " colliders count as poles / railings:");
            foreach (var g in groups) sb.Append("\n  " + g.Value + " x " + g.Key);
            sb.Append("\n  refused:");
            foreach (var g in refusedWhy) sb.Append("\n    " + g.Value + " x " + g.Key);
            return Log(sb.ToString());
        }

        /// <summary>Every connector there now: key, name, position (m).</summary>
        public static string Connectors
        {
            get
            {
                LiveConnectors.Refresh(true);
                return string.Join(" | ", LiveConnectors.All.Select(c =>
                {
                    var p = c.Position;
                    return c.Info.Key + " '" + c.Info.Name + "' at " + p.x.ToString("0.00", CultureInfo.InvariantCulture) + "," +
                           p.y.ToString("0.00", CultureInfo.InvariantCulture) + "," + p.z.ToString("0.00", CultureInfo.InvariantCulture);
                }));
            }
        }
    }
}

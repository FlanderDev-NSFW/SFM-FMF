using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using FMF.Logic.Links;
using RestraintHub;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;
using ApiKind = RestraintHub.LinkKind;
using LinkKind = FMF.Logic.Links.LinkKind;

namespace FMF.Links
{
    /// <summary>
    /// FMF's links (docs/plans/FMF-Connectors.md): chains, ropes and leashes between two connectors, one end on her. Each frame
    /// (late, after the game moved her): every link's ends are found, its chain simulated (NippleTether's <see cref="TetherChain"/>,
    /// her body as capsules, the level through <see cref="EnvironmentProbe"/>) and drawn (<see cref="LinkDraw"/>); a link to the
    /// world holds her back - of her step only the part that would take its body end beyond the link's length is undone
    /// (<see cref="PointControl.Hold"/>, <c>CharacterController.Move</c>), she is never pulled; a breast end draws that breast out
    /// first through BreastPhysics. A body-to-body link never pulls her limbs (drawn at least as long as its ends are apart).
    /// <para>
    /// Links come off by themselves when an end is gone for a second (taken off, picked up), when the game moves her elsewhere
    /// (a teleport over 1.5 m or another map: world links only - doors and fast travel are refused while she is held, <see
    /// cref="TravelGuard"/>), with the escape key, or in the Links tab. Saved in the slot (<see cref="SaveKey"/>); after a load
    /// they are hooked again as soon as both ends are there (else dropped after 15 s).
    /// </para>
    /// </summary>
    internal static class LinkSystem
    {
        public const string SaveKey = "FMF.Links";
        private const float GoneAfter = 1f, TeleportMetres = 1.5f, PendingSeconds = 15f;

        private sealed class Run
        {
            public LinkData Data;
            public TetherChain Chain;
            public LinkDraw Draw;
            public float MissingFor;
            public float Stretch;
            public bool ToWorld;
            /// <summary>The body end relative to her root, smoothed (~0.5 s), and how far it swings around that (a foot while she
            /// walks): she is held by root + smoothed offset, the reach shortened by the swing.</summary>
            public Vector3 Offset;
            public float Swing;
            public bool HasOffset;
        }

        private static readonly List<Run> _runs = new List<Run>();
        private static readonly List<LinkData> _pending = new List<LinkData>();
        private static float _pendingUntil;
        private static string _stage;
        private static Vector3 _last;
        private static bool _hasLast;
        private static EnvironmentProbe _probe;
        private static readonly List<BodyCollider> _colliders = new List<BodyCollider>();
        private static readonly bool[] _breastHeld = new bool[2];
        private static long _ticks;
        private static int _frames;
        public static string Status = "-", Timing = "-";
        public static float HeldLastFrame;

        public static int Count => _runs.Count;
        internal static TetherChain ChainAt(int i) => i >= 0 && i < _runs.Count ? _runs[i].Chain : null;
        internal static IReadOnlyList<BodyCollider> BodyShapes => _colliders;
        public static IEnumerable<LinkData> Links => _runs.Select(r => r.Data);
        public static int Pending => _pending.Count;
        /// <summary>The hooked links, then those waiting for their ends after a load.</summary>
        public static IEnumerable<LinkData> AllLinks => _runs.Select(r => r.Data).Concat(_pending);
        public static bool IsPending(LinkData d) => _pending.Contains(d);
        public static bool DropPending(LinkData d)
        {
            if (!_pending.Remove(d)) return false;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: waiting link dropped by the player: " + Describe(d));
            return true;
        }

        /// <summary>She is held at a place: a link to the world is hooked.</summary>
        public static bool HoldsAtPlace => _runs.Any(r => r.ToWorld);

        public static void Connect()
        {
            Backend.LinksFn = () => _runs.Select(Info).ToList();
            Backend.LinkFn = (a, b, kind, length, by) => Hook(a, b, (LinkKind)(int)kind, length, by);
            Backend.UnlinkFn = (a, b, by) => Unhook(a, b, by);
            Backend.UnlinkAllFn = (key, by) => UnhookAt(key, by);
            Backend.SetLinkLengthFn = (a, b, length) => SetLength(a, b, length);
            BreastLink.Connect();
            HookCamera();
        }

        // --- hooking and unhooking -------------------------------------------------------------------------------------------

        /// <summary>Hooks a link between two connectors that are there now: null when hooked, else why not.</summary>
        public static string Hook(string a, string b, LinkKind kind, float length, string by)
        {
            if (PlayerController.Instance == null) return "not in a stage";
            LiveConnectors.Refresh(true);
            var ca = LiveConnectors.Find(a ?? "");
            var cb = LiveConnectors.Find(b ?? "");
            if (ca == null) return "no connector '" + a + "' here";
            if (cb == null) return "no connector '" + b + "' here";
            string why = LinkRules.CanLink(ca.Info, cb.Info, _runs.Select(r => r.Data).ToList()) ?? Between(ca.Position, cb.Position);
            if (why != null) return why;
            var data = new LinkData { A = a, B = b, Kind = kind, Length = LinkRules.ClampLength(length) };
            Add(data, ca, cb);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: hooked " + Describe(data) + " by " + by);
            Raise(data, true, by);
            return null;
        }

        /// <summary>A link is hooked only where nothing solid is between its ends: a chain cannot be threaded through a wall (hung
        /// on that line it stayed caught on both sides of it, 4 m "stretch" [observed 2026-12-19]). Her body and her things do not
        /// count; the last 5 cm at each end are left out (the anchor's own pole or wall).</summary>
        public static string Between(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float dist = d.magnitude;
            if (dist < 0.15f) return null;
            d /= dist;
            var hits = Physics.RaycastAll(a + d * 0.05f, d, dist - 0.1f, MapAnchors.Mask, QueryTriggerInteraction.Ignore);
            var player = PlayerController.Instance == null ? null : PlayerController.Instance.transform;
            foreach (var h in hits)
            {
                var c = h.collider;
                if (c == null || player != null && c.transform.IsChildOf(player)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // a loose thing is pushed aside
                bool blocker = false;
                for (Transform t = c.transform; t != null && !blocker; t = t.parent)
                    blocker = t.name.IndexOf("PlayerBlocker", StringComparison.OrdinalIgnoreCase) >= 0;
                if (blocker) continue;
                return "something is in the way (" + c.name + ")";
            }
            return null;
        }

        private static Run Add(LinkData data, LiveConnector ca, LiveConnector cb)
        {
            bool fine = IsBreast(ca.Info.Pull) || IsBreast(cb.Info.Pull);
            var run = new Run
            {
                Data = data,
                Chain = new TetherChain(LinkDraw.Pitch(data.Kind, fine), LinkDraw.Thickness(data.Kind, fine), data.Length),
                Draw = new LinkDraw(data.Kind, fine),
                ToWorld = !ca.Info.OnBody || !cb.Info.OnBody,
            };
            if (data.Kind != LinkKind.Chain) { run.Chain.Friction = 0.8f; run.Chain.Damping = 1.5f; }
            _runs.Add(run);
            return run;
        }

        public static bool Unhook(string a, string b, string by)
        {
            var run = _runs.FirstOrDefault(r => r.Data.Has(a) && r.Data.Has(b));
            if (run == null) return false;
            Remove(run, by);
            return true;
        }

        public static int UnhookAt(string key, string by)
        {
            var list = _runs.Where(r => r.Data.Has(key)).ToList();
            foreach (var r in list) Remove(r, by);
            return list.Count;
        }

        public static int UnhookAll(string by)
        {
            var list = _runs.ToList();
            foreach (var r in list) Remove(r, by);
            return list.Count;
        }

        public static bool SetLength(string a, string b, float length)
        {
            var run = _runs.FirstOrDefault(r => r.Data.Has(a) && r.Data.Has(b));
            if (run == null) return false;
            run.Data.Length = LinkRules.ClampLength(length);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: length " + Describe(run.Data));
            return true;
        }

        public static bool SetKind(string a, string b, LinkKind kind)
        {
            var run = _runs.FirstOrDefault(r => r.Data.Has(a) && r.Data.Has(b));
            if (run == null || run.Data.Kind == kind) return run != null;
            var data = run.Data;
            Remove(run, null);
            data.Kind = kind;
            var ca = LiveConnectors.Find(data.A);
            var cb = LiveConnectors.Find(data.B);
            if (ca != null && cb != null) Add(data, ca, cb);
            else _pending.Add(data);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: kind " + Describe(data));
            return true;
        }

        private static void Remove(Run run, string by)
        {
            _runs.Remove(run);
            run.Draw.Destroy();
            if (by == null) return; // replaced in place (kind change)
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: unhooked " + Describe(run.Data) + " by " + by);
            Raise(run.Data, false, by);
        }

        private static void Raise(LinkData data, bool hooked, string by)
        {
            var info = new LinkInfo { A = data.A, B = data.B, NameA = NameOf(data.A), NameB = NameOf(data.B), Kind = (ApiKind)(int)data.Kind, Length = data.Length, ToWorld = ConnectorKey.IsWorld(data.A) || ConnectorKey.IsWorld(data.B) };
            Hub.RaiseLinkChanged(info, hooked, by);
            Missions.LinkEvent(hooked ? "RtHub_Linked" : "RtHub_Unlinked", data.A, data.B, by);
        }

        public static LinkInfo Info(LinkData d) => Info(_runs.FirstOrDefault(r => r.Data == d) ?? new Run { Data = d });

        private static LinkInfo Info(Run r) => new LinkInfo
        {
            A = r.Data.A, B = r.Data.B, NameA = NameOf(r.Data.A), NameB = NameOf(r.Data.B), Kind = (ApiKind)(int)r.Data.Kind,
            Length = r.Data.Length, ToWorld = r.ToWorld, Stretch = r.Stretch,
        };

        public static float StretchOf(LinkData d) => _runs.FirstOrDefault(r => r.Data == d)?.Stretch ?? 0f;

        public static string NameOf(string key)
        {
            var c = LiveConnectors.Find(key);
            if (c != null) return c.Info.Name;
            return ConnectorKey.KindOf(key) == "map" ? "a pole / railing" : key;
        }

        private static string Describe(LinkData d) =>
            d.Kind + " " + (d.Length * 100f).ToString("0", CultureInfo.InvariantCulture) + " cm: " + d.A + " ~ " + d.B;

        // --- save ---------------------------------------------------------------------------------------------------------

        public static void OnSave()
        {
            var all = _runs.Select(r => r.Data).Concat(_pending).ToList();
            SaveRapper.Save(SaveKey, LinkSave.Write(all));
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: saved " + all.Count);
        }

        public static void OnLoad()
        {
            foreach (var r in _runs.ToList()) Remove(r, null);
            _pending.Clear();
            _pending.AddRange(LinkSave.Read(SaveRapper.Load(SaveKey, "")));
            _pendingUntil = -1f; // the clock starts when she is on a stage
            _stage = null;
            _hasLast = false;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] links: loaded " + _pending.Count + " (hooked again once both ends are there)");
        }

        public static void OnNewGame()
        {
            foreach (var r in _runs.ToList()) Remove(r, null);
            _pending.Clear();
            ReleaseBreasts();
        }

        // --- per frame ----------------------------------------------------------------------------------------------------

        /// <summary>Late each frame (FmfBehaviour.LateUpdate), after the game moved her.</summary>
        public static void LateTick()
        {
            var player = PlayerController.Instance;
            string stage = Placements.Stage;
            if (player == null || GameState.GameStateData == null || stage == null)
            {
                foreach (var r in _runs) r.Draw.Draw(null, false);
                _hasLast = false;
                return;
            }
            long t0 = Stopwatch.GetTimestamp();
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (stage != _stage)
            {
                if (_stage != null) DropWorld(r => ConnectorKey.StageOf(WorldEnd(r.Data)) != stage, "moved");
                _stage = stage;
                _hasLast = false;
                if (_pending.Count > 0) _pendingUntil = Time.unscaledTime + PendingSeconds;
            }
            if (_pendingUntil < 0f) _pendingUntil = Time.unscaledTime + PendingSeconds;
            Vector3 pos = player.transform.position;
            if (_hasLast && (pos - _last).magnitude > TeleportMetres && HoldsAtPlace) DropWorld(r => true, "moved");
            HookPending();

            LiveConnectors.Refresh(false);
            var holds = new List<(Vector3 Body, Vector3 Anchor, float Reach)>();
            foreach (var run in _runs.ToList())
            {
                var ca = LiveConnectors.Find(run.Data.A);
                var cb = LiveConnectors.Find(run.Data.B);
                if (ca == null || cb == null)
                {
                    run.MissingFor += dt;
                    run.Draw.Draw(null, false);
                    if (run.MissingFor > GoneAfter) Remove(run, "gone");
                    continue;
                }
                run.MissingFor = 0f;
                bool swap = !ca.Info.OnBody;
                LiveConnector body = swap ? cb : ca, other = swap ? ca : cb;
                if (!other.Info.OnBody && body.Info.Pull != PullEffect.None)
                {
                    float reach = run.Data.Length + (IsBreast(body.Info.Pull) && BreastLink.Active ? 0.04f : 0f);
                    // A foot swings ahead of and behind her root as she walks, and holding back only undoes her root's step: an
                    // ankle on 1.5 m got 31 cm further [observed 2026-12-19]. Held by her root plus the end's smoothed offset,
                    // the reach less the swing around it.
                    Vector3 off = body.Position - pos;
                    if (!run.HasOffset) { run.Offset = off; run.HasOffset = true; run.Swing = 0f; }
                    run.Offset = Vector3.Lerp(run.Offset, off, 1f - Mathf.Exp(-dt / 0.5f));
                    Vector3 dev = off - run.Offset;
                    dev.y = 0f;
                    run.Swing = Mathf.Min(0.5f, Mathf.Max(dev.magnitude, run.Swing * Mathf.Exp(-dt / 2f)));
                    holds.Add((pos + run.Offset, other.Position, Mathf.Max(0.1f, reach - run.Swing)));
                }
            }
            HoldBack(player, pos, holds);
            _last = player.transform.position;
            _hasLast = true;

            _ticks += Stopwatch.GetTimestamp() - t0;
            if (++_frames >= 120)
            {
                Timing = (_ticks * 1000.0 / Stopwatch.Frequency / _frames).ToString("0.00", CultureInfo.InvariantCulture) + " ms a frame for " + _runs.Count + " links (average of " + _frames + ")";
                _ticks = 0;
                _frames = 0;
            }
            Status = _runs.Count + " links" + (_pending.Count > 0 ? ", " + _pending.Count + " waiting" : "") + ", held back " +
                     (HeldLastFrame * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " cm last frame; " +
                     string.Join("; ", _runs.Select(r => r.Data.Kind + " " + (r.Data.Length * 100f).ToString("0") + " cm stretch " + (r.Stretch * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " cm"));
        }

        // --- the chains: simulated and drawn as the main camera is about to draw (after every LateUpdate - BreastPhysics moves
        // her breasts there - so an end on a nipple is where the nipple is drawn; as NippleTether) ---------------------------------

        private static Camera.CameraCallback _preCull;
        private static int _drawnFrame = -1;
        private static float _lastSim;

        private static void HookCamera()
        {
            if (_preCull != null) return;
            _preCull = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Camera.CameraCallback>(new Action<Camera>(PreCull));
            Camera.onPreCull = Camera.onPreCull == null
                ? _preCull
                : Il2CppSystem.Delegate.Combine(Camera.onPreCull, _preCull).Cast<Camera.CameraCallback>();
        }

        private static void PreCull(Camera cam)
        {
            if (cam == null || cam != Camera.main || _drawnFrame == Time.frameCount) return;
            _drawnFrame = Time.frameCount;
            long t0 = Stopwatch.GetTimestamp();
            try { Simulate(); }
            catch (Exception e) { Plugin.Fail("links (drawing)", e); }
            _ticks += Stopwatch.GetTimestamp() - t0;
        }

        private static void Simulate()
        {
            var player = PlayerController.Instance;
            if (player == null || Placements.Stage == null || _runs.Count == 0 && !_breastHeld[0] && !_breastHeld[1])
            {
                NippleRings.Tick();
                return;
            }
            float now = Time.time;
            float dt = Mathf.Clamp(now - _lastSim, 0f, 0.1f);
            _lastSim = now;
            NippleRings.Tick();
            BodyColliders();
            _probe ??= new EnvironmentProbe();
            _probe.Player = player.transform;
            bool[] breasts = new bool[2];
            foreach (var run in _runs)
            {
                var ca = LiveConnectors.Find(run.Data.A);
                var cb = LiveConnectors.Find(run.Data.B);
                if (ca == null || cb == null) { run.Draw.Draw(null, false); continue; }
                // The body end is the chain's A (its joints next to A stay out of her body's way).
                bool swap = !ca.Info.OnBody;
                LiveConnector body = swap ? cb : ca, other = swap ? ca : cb;
                Vector3 pBody = body.Position, pOther = other.Position;
                bool bodyToBody = other.Info.OnBody;
                float apart = Vector3.Distance(pBody, pOther);
                var c = run.Chain;
                c.SetLength(LinkRules.DrawnLength(run.Data, bodyToBody, apart));
                c.Colliders.Clear();
                c.Colliders.AddRange(_colliders);
                c.SkipNearB = bodyToBody ? 2 : 0;
                c.Environment = _probe;
                c.Update(dt, N(pBody), N(pOther));
                run.Stretch = c.Stretch;
                run.Draw.Draw(c, true);
                Breast(body, pOther, run.Data.Length, breasts);
                if (bodyToBody) Breast(other, pBody, run.Data.Length, breasts);
            }
            for (int s = 0; s < 2; s++)
                if (_breastHeld[s] && !breasts[s]) BreastLink.Release(s);
            Array.Copy(breasts, _breastHeld, 2);
        }

        /// <summary>Undo the part of her step (since the last frame) that takes a held body point beyond its link's reach.</summary>
        private static void HoldBack(PlayerController player, Vector3 pos, List<(Vector3 Body, Vector3 Anchor, float Reach)> holds)
        {
            HeldLastFrame = 0f;
            if (!_hasLast || holds.Count == 0) return;
            var cc = player.GetComponent<CharacterController>();
            if (cc == null || !cc.enabled) return;
            NVector3 moved = N(pos - _last);
            moved.Y = 0f;
            NVector3 total = NVector3.Zero;
            for (int pass = 0; pass < 2; pass++)
                foreach (var h in holds)
                {
                    NVector3 before = N(h.Body) - moved; // where the point was before this frame's step
                    total += PointControl.Hold(before, N(h.Anchor), h.Reach, moved + total);
                }
            if (total.LengthSquared() < 1e-10f) return;
            cc.Move(new Vector3(total.X, 0f, total.Z));
            HeldLastFrame = total.Length();
        }

        private static bool IsBreast(PullEffect p) => p == PullEffect.BreastLeft || p == PullEffect.BreastRight;

        private static void Breast(LiveConnector end, Vector3 towards, float length, bool[] held)
        {
            if (!IsBreast(end.Info.Pull) || !BreastLink.Active) return;
            int side = end.Info.Pull == PullEffect.BreastLeft ? 0 : 1;
            BreastLink.Hold(side, towards, length, end.Position, 0.06f);
            held[side] = true;
        }

        private static void ReleaseBreasts()
        {
            for (int s = 0; s < 2; s++) if (_breastHeld[s]) { BreastLink.Release(s); _breastHeld[s] = false; }
        }

        private static void HookPending()
        {
            if (_pending.Count == 0) return;
            LiveConnectors.Refresh(false);
            foreach (var d in _pending.ToList())
            {
                var ca = LiveConnectors.Find(d.A);
                var cb = LiveConnectors.Find(d.B);
                if (ca == null || cb == null) continue;
                _pending.Remove(d);
                if (LinkRules.CanLink(ca.Info, cb.Info, _runs.Select(r => r.Data).ToList()) is string why)
                {
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] links: saved link not hooked again (" + why + "): " + Describe(d));
                    continue;
                }
                Add(d, ca, cb);
                Plugin.Logger.LogInfo("[SFM-ACCEPT] links: hooked again after the load: " + Describe(d));
                Raise(d, true, "load");
            }
            if (_pending.Count > 0 && Time.unscaledTime > _pendingUntil)
            {
                foreach (var d in _pending) Plugin.Logger.LogInfo("[SFM-ACCEPT] links: saved link dropped (an end is not there): " + Describe(d));
                _pending.Clear();
            }
        }

        private static string WorldEnd(LinkData d) => ConnectorKey.IsWorld(d.A) ? d.A : ConnectorKey.IsWorld(d.B) ? d.B : "";

        private static void DropWorld(Func<Run, bool> which, string by)
        {
            foreach (var r in _runs.Where(r => r.ToWorld && which(r)).ToList()) Remove(r, by);
        }

        // --- her body for the chains (NippleTether's shares of her bone lengths) ------------------------------------------

        private static void BodyColliders()
        {
            _colliders.Clear();
            var anim = PlayerController.Instance?.Pca?.Animator;
            if (anim == null) return;
            Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), chest = B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine), neck = B(HumanBodyBones.Neck), head = B(HumanBodyBones.Head);
            if (hips != null && chest != null && neck != null)
            {
                float spine = Vector3.Distance(hips.position, neck.position);
                _colliders.Add(BodyCollider.Capsule(N(hips.position), N(chest.position), 0.27f * spine));
                _colliders.Add(BodyCollider.Capsule(N(chest.position), N(neck.position), 0.22f * spine));
                if (head != null)
                {
                    Vector3 up = (head.position - neck.position).normalized;
                    _colliders.Add(BodyCollider.Sphere(N(head.position + up * 0.2f * spine), 0.24f * spine));
                }
            }
            void Limb(HumanBodyBones a, HumanBodyBones b, float share)
            {
                Transform ta = B(a), tb = B(b);
                if (ta == null || tb == null) return;
                _colliders.Add(BodyCollider.Capsule(N(ta.position), N(tb.position), share * Vector3.Distance(ta.position, tb.position)));
            }
            Limb(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.10f);
            Limb(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.08f);
            Limb(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.10f);
            Limb(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.08f);
            Limb(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.22f);
            Limb(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.12f);
            Limb(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.22f);
            Limb(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.12f);
            for (int side = 0; side < 2; side++)
                if (HerBreasts.Sphere(side, out Vector3 centre, out float radius)) _colliders.Add(BodyCollider.Sphere(N(centre), radius));
        }

        private static NVector3 N(Vector3 v) => new NVector3(v.x, v.y, v.z);
    }
}

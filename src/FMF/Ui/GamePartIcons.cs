using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Object3D.Player.Scripts.Costume;
using FMF.Logic.Core;
using UnityEngine;

namespace FMF.Ui
{
    /// <summary>
    /// Icon subjects for the game's own costume parts (the game has no pictures for them; its menu lists names). Each part is an
    /// inactive child of her avatar (<c>CosplayParent/&lt;series&gt;</c>, <c>CosplayController.parts[index]</c>, docs/knowledge
    /// shop-and-items.md) with skinned meshes on her bones: each renderer is baked in her current pose (<c>BakeMesh</c> with its
    /// scale; the object need not be active) and placed in her space, front towards +Z, for <see cref="Icons"/>.
    /// </summary>
    internal static class GamePartIcons
    {
        /// <summary>The last subject's pieces: renderer, vertices, bounds, place, shader and clipping values (diagnostics).</summary>
        public static string Report = "-";

        private static string Describe(Renderer r, Mesh mesh, Vector3 pos)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(r.name).Append(" s").Append(r.transform.lossyScale.ToString("F3")).Append(r is SkinnedMeshRenderer sk && sk.rootBone != null ? " root " + sk.rootBone.name + " " + sk.rootBone.lossyScale.ToString("F3") : "").Append(" v").Append(mesh.vertexCount).Append(" b").Append(mesh.bounds.size.ToString("F2")).Append(" at").Append(pos.ToString("F2"));
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                sb.Append(" [").Append(m.name).Append(' ').Append(m.shader != null ? m.shader.name : "-");
                foreach (string prop in new[] { "_Clipping_Level", "_Tweak_transparency", "_Inverse_Clipping", "_ClippingLevel" })
                    if (m.HasProperty(prop)) sb.Append(' ').Append(prop).Append('=').Append(m.GetFloat(prop).ToString("0.##"));
                sb.Append(']');
            }
            return sb.ToString();
        }

        /// <summary>The Rubber Suit's part is an empty object (<c>RubberSuitDummy</c>): the game draws the suit as an extra material
        /// on her body mesh (<c>Selestia_bodyRubberSuit</c>, observed 2026-12-09). Its icon: her body baked, drawn with that
        /// material only (hers while she wears it, else the game's <c>AssetReferencer.RubberSuit</c>), on the body's last submesh.</summary>
        private static void RubberSuit(GameObject part, Transform root, List<IconPiece> pieces, List<string> report,
                                       Func<Transform, Vector3> scaleOf, Action<Bounds, Vector3, Quaternion, Vector3> grow)
        {
            var pca = PlayerController.Instance?.Pca;
            var refs = pca?.PlayerAvatarObjectReferencer;
            if (refs == null || refs.RubberSuitDummy == null || refs.RubberSuitDummy.Pointer != part.Pointer) return;
            var body = refs.bodyMeshRenderer;
            var material = pca.PlayerBodyMaterialController?.RubberSuitMaterial;
            if (material == null) material = ExposureUnnoticed2.Object3D.IngameManager.AssetReferencer.Instance?.RubberSuit;
            if (body == null || body.sharedMesh == null || material == null) return;
            var mesh = new Mesh { name = "FMF icon rubber suit" };
            body.BakeMesh(mesh, true);
            // The body mesh has two submeshes (a small one first, material "A"); the game draws the suit as an extra material
            // over the last one - the icon keeps only that one.
            if (mesh.subMeshCount > 1)
            {
                var triangles = mesh.GetTriangles(mesh.subMeshCount - 1);
                mesh.subMeshCount = 1;
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
            }
            var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(1);
            mats[0] = material;
            var piece = new IconPiece
            {
                Mesh = mesh,
                Materials = mats,
                Position = root.InverseTransformPoint(body.transform.position),
                Rotation = Quaternion.Inverse(root.rotation) * body.transform.rotation,
                Scale = scaleOf(body.transform),
                Owned = true,
            };
            pieces.Add(piece);
            report.Add(Describe(body, mesh, piece.Position) + " (rubber suit: " + material.name + ")");
            grow(mesh.bounds, piece.Position, piece.Rotation, piece.Scale);
        }

        public static (List<IconPiece> Pieces, Vector3 Focus, float Radius) Subject(ItemDef item)
        {
            var pieces = new List<IconPiece>();
            if (!Clothes.Resolve(item, out var series, out int index, out _)) return (pieces, Vector3.zero, 0f);
            var avatar = PlayerController.Instance?.Pca?.Animator;
            var parent = avatar == null ? null : avatar.transform.Find("CosplayParent");
            int s = (int)series;
            if (parent == null || s < 0 || s >= parent.childCount) return (pieces, Vector3.zero, 0f);
            var controller = parent.GetChild(s).GetComponent<CosplayController>();
            var parts = controller == null ? null : controller.parts;
            if (parts == null || index < 0 || index >= parts.Length || parts[index] == null) return (pieces, Vector3.zero, 0f);
            var root = avatar.transform;
            var report = new List<string> { item.Id };
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            void Grow(Bounds b, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = pos + rot * Vector3.Scale(scale, corner);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            var part = parts[index].transform;
            // Only what shows when the part is on: inactive children are its other variants / options (observed 2026-11-27: with
            // them, a plaid scarf appeared in every neck part's icon). The part's own object is off while she does not wear it.
            bool Shows(Component c)
            {
                if (c is Renderer r && !r.enabled) return false;
                for (var t = c.transform; t != null && t != part; t = t.parent)
                    if (!t.gameObject.activeSelf) return false;
                return true;
            }
            // A piece's scale relative to her (the baked mesh is in the renderer's unscaled space - observed 2026-12-09: the
            // JumpSuit's renderer has scale 12, the suit came out 1/12 its size).
            Vector3 ScaleOf(Transform t)
            {
                Vector3 a = t.lossyScale, b = root.lossyScale;
                return new Vector3(a.x / Math.Max(1e-6f, b.x), a.y / Math.Max(1e-6f, b.y), a.z / Math.Max(1e-6f, b.z));
            }
            foreach (var smr in parts[index].GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null || !Shows(smr)) continue;
                var mesh = new Mesh { name = "FMF icon " + item.Id };
                smr.BakeMesh(mesh, true);
                bool owned = true;
                if (mesh.bounds.size.sqrMagnitude < 1e-8f)
                {
                    // Baked to nothing (observed: the general Necktie, whose bones an Animator of its own drives): its rest pose.
                    UnityEngine.Object.Destroy(mesh);
                    mesh = smr.sharedMesh;
                    owned = false;
                }
                var piece = new IconPiece
                {
                    Mesh = mesh,
                    Materials = smr.sharedMaterials,
                    Position = root.InverseTransformPoint(smr.transform.position),
                    Rotation = Quaternion.Inverse(root.rotation) * smr.transform.rotation,
                    Scale = ScaleOf(smr.transform),
                    Owned = owned,
                };
                pieces.Add(piece);
                report.Add(Describe(smr, mesh, piece.Position));
                Grow(mesh.bounds, piece.Position, piece.Rotation, piece.Scale);
            }
            foreach (var mr in parts[index].GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = mr == null ? null : mr.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null || !Shows(mr)) continue;
                var piece = new IconPiece
                {
                    Mesh = filter.sharedMesh,
                    Materials = mr.sharedMaterials,
                    Position = root.InverseTransformPoint(mr.transform.position),
                    Rotation = Quaternion.Inverse(root.rotation) * mr.transform.rotation,
                    Scale = ScaleOf(mr.transform),
                };
                pieces.Add(piece);
                report.Add(Describe(mr, filter.sharedMesh, piece.Position));
                Grow(filter.sharedMesh.bounds, piece.Position, piece.Rotation, piece.Scale);
            }
            if (pieces.Count == 0) RubberSuit(parts[index], root, pieces, report, ScaleOf, Grow);
            Report = string.Join(" | ", report);
            if (pieces.Count == 0) return (pieces, Vector3.zero, 0f);
            var focus = (min + max) * 0.5f;
            return (pieces, focus, Math.Max(0.03f, (max - min).magnitude * 0.5f));
        }
    }
}

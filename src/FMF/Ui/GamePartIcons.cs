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
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            void Grow(Bounds b, Vector3 pos, Quaternion rot)
            {
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = pos + rot * corner;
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
            foreach (var smr in parts[index].GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null || !Shows(smr)) continue;
                var mesh = new Mesh { name = "FMF icon " + item.Id };
                smr.BakeMesh(mesh, true);
                var piece = new IconPiece
                {
                    Mesh = mesh,
                    Materials = smr.sharedMaterials,
                    Position = root.InverseTransformPoint(smr.transform.position),
                    Rotation = Quaternion.Inverse(root.rotation) * smr.transform.rotation,
                    Owned = true,
                };
                pieces.Add(piece);
                Grow(mesh.bounds, piece.Position, piece.Rotation);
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
                };
                pieces.Add(piece);
                Grow(filter.sharedMesh.bounds, piece.Position, piece.Rotation);
            }
            if (pieces.Count == 0) return (pieces, Vector3.zero, 0f);
            var focus = (min + max) * 0.5f;
            return (pieces, focus, Math.Max(0.03f, (max - min).magnitude * 0.5f));
        }
    }
}

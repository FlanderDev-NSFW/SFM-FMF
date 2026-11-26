using System.Collections.Generic;
using ExposureUnnoticed2.Master.Cosplay;
using FMF.Clothing;
using FMF.Logic;
using UnityEngine;

namespace FMF.Spike
{
    /// <summary>
    /// Spike 1 test item (docs/plans/FMF.md): a band around her chest in the General (Upper Body) series that covers her breasts
    /// and back like the game's suit shirt, with a strangeness bonus. Drawn as a plain magenta ring, only to see it on and off.
    /// </summary>
    internal static class SpikeItems
    {
        public static void Register()
        {
            CostumeRecords.Register(new ClothingItem
            {
                Id = "fmf.spike/chest_band",
                Series = CosplayType.GeneralUpperBody,
                Name = "FMF Test Band",
                Description = "A test item of FMF: covers her breasts and back.",
                Covers = Coverage.Parse(new[] { "boobs", "back" }),
                StrangeBonus = 3,
                Build = BuildBand,
            });
        }

        private static GameObject BuildBand(Transform bodyObject)
        {
            var go = new GameObject("FMF chest_band");
            go.transform.SetParent(bodyObject, false);
            go.AddComponent<MeshFilter>().sharedMesh = Ring(0.17f, 0.13f, 0.025f, 48, 8);
            var shader = Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
            var material = new Material(shader);
            material.SetColor("_Color", new Color(1f, 0.1f, 0.8f));
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            go.AddComponent<FollowChest>();
            return go;
        }

        /// <summary>An elliptical torus in the XZ plane (radii a, b; tube r).</summary>
        private static Mesh Ring(float a, float b, float r, int around, int tube)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < around; i++)
            {
                float u = i * Mathf.PI * 2f / around;
                var center = new Vector3(Mathf.Cos(u) * a, 0f, Mathf.Sin(u) * b);
                var outward = new Vector3(Mathf.Cos(u) * b, 0f, Mathf.Sin(u) * a).normalized;
                for (int j = 0; j < tube; j++)
                {
                    float v = j * Mathf.PI * 2f / tube;
                    vertices.Add(center + outward * (Mathf.Cos(v) * r) + Vector3.up * (Mathf.Sin(v) * r));
                    int i2 = (i + 1) % around, j2 = (j + 1) % tube;
                    int p = i * tube + j, q = i2 * tube + j, s = i * tube + j2, t = i2 * tube + j2;
                    triangles.AddRange(new[] { p, q, t, p, t, s });
                }
            }
            var mesh = new Mesh();
            mesh.vertices = vertices.ToArray();
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>Keeps the band at her chest bone, level with her body (the bone's own axes are not known here).</summary>
    public sealed class FollowChest : MonoBehaviour
    {
        public FollowChest(System.IntPtr pointer) : base(pointer) { }

        private Transform _chest;

        private void LateUpdate()
        {
            if (_chest == null)
            {
                var player = ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance;
                var anim = player == null || player.Pca == null ? null : player.Pca.Animator;
                _chest = anim == null ? null : anim.GetBoneTransform(HumanBodyBones.Chest);
                if (_chest == null) return;
            }
            transform.position = _chest.position;
            var root = _chest.root;
            transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(root.forward, Vector3.up), Vector3.up);
        }
    }
}

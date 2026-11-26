namespace FMF.Logic.Gltf
{
    /// <summary>
    /// glTF (right-handed, +Y up) to Unity (left-handed, +Y up) by mirroring X, as Cosplay Loader does (negate X, swap the
    /// triangle winding; docs/knowledge/cosplay-loader.md). Points and directions: (-x, y, z). Matrices: S M S with
    /// S = diag(-1, 1, 1, 1). Rotations: (x, -y, -z, w). Tangents: (-x, y, z, -w) - a mirror flips the bitangent's side
    /// (derived, not yet seen in game: Cosplay Loader recalculates tangents). Pure arrays, new copies.
    /// Verified: unit tests (a point moved by a matrix, then mirrored, equals the mirrored point moved by the converted matrix;
    /// winding; quaternion against the converted matrix).
    /// </summary>
    public static class UnityAxes
    {
        public static float[] Points(float[] xyz)
        {
            var r = (float[])xyz.Clone();
            for (int i = 0; i < r.Length; i += 3) r[i] = -r[i];
            return r;
        }

        public static float[] Tangents(float[] xyzw)
        {
            var r = (float[])xyzw.Clone();
            for (int i = 0; i < r.Length; i += 4)
            {
                r[i] = -r[i];
                r[i + 3] = -r[i + 3];
            }
            return r;
        }

        public static int[] Triangles(int[] tri)
        {
            var r = (int[])tri.Clone();
            for (int i = 0; i + 2 < r.Length; i += 3)
            {
                int t = r[i + 1];
                r[i + 1] = r[i + 2];
                r[i + 2] = t;
            }
            return r;
        }

        /// <summary>Any number of column-major 4x4 matrices: the entries in the x row or the x column (not both) change sign.</summary>
        public static float[] Matrices(float[] m16)
        {
            var r = (float[])m16.Clone();
            for (int i = 0; i < r.Length; i++)
            {
                int col = (i % 16) / 4, row = i % 4;
                if ((col == 0) != (row == 0)) r[i] = -r[i];
            }
            return r;
        }

        public static float[] Rotation(float[] xyzw) => new[] { xyzw[0], -xyzw[1], -xyzw[2], xyzw[3] };

        /// <summary>glTF's v runs down from the image's top row; for a texture loaded top row up (Unity's LoadImage), use 1 - v.</summary>
        public static float[] FlipV(float[] uv)
        {
            var r = (float[])uv.Clone();
            for (int i = 1; i < r.Length; i += 2) r[i] = 1 - r[i];
            return r;
        }
    }
}

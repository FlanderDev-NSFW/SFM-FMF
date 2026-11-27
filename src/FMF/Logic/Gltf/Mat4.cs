using System;

namespace FMF.Logic.Gltf
{
    /// <summary>
    /// 4x4 matrices as 16 floats, column-major like glTF (<c>m[column * 4 + row]</c>), and quaternions as x, y, z, w.
    /// Verified: unit tests (TRS composition against hand-computed values, a parent-child chain).
    /// </summary>
    public static class Mat4
    {
        public static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        /// <summary>T * R * S, as glTF composes a node's translation, rotation (unit quaternion x, y, z, w) and scale.</summary>
        public static float[] FromTrs(float[] t, float[] q, float[] s)
        {
            double x = q[0], y = q[1], z = q[2], w = q[3];
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (n > 0) { x /= n; y /= n; z /= n; w /= n; }
            else { x = y = z = 0; w = 1; }
            var m = new float[16];
            m[0] = (float)((1 - 2 * (y * y + z * z)) * s[0]);
            m[1] = (float)((2 * (x * y + z * w)) * s[0]);
            m[2] = (float)((2 * (x * z - y * w)) * s[0]);
            m[4] = (float)((2 * (x * y - z * w)) * s[1]);
            m[5] = (float)((1 - 2 * (x * x + z * z)) * s[1]);
            m[6] = (float)((2 * (y * z + x * w)) * s[1]);
            m[8] = (float)((2 * (x * z + y * w)) * s[2]);
            m[9] = (float)((2 * (y * z - x * w)) * s[2]);
            m[10] = (float)((1 - 2 * (x * x + y * y)) * s[2]);
            m[12] = t[0];
            m[13] = t[1];
            m[14] = t[2];
            m[15] = 1;
            return m;
        }

        /// <summary>a * b (b applied first).</summary>
        public static float[] Multiply(float[] a, float[] b)
        {
            var r = new float[16];
            for (int col = 0; col < 4; col++)
                for (int row = 0; row < 4; row++)
                {
                    double sum = 0;
                    for (int k = 0; k < 4; k++) sum += (double)a[k * 4 + row] * b[col * 4 + k];
                    r[col * 4 + row] = (float)sum;
                }
            return r;
        }

        /// <summary>The inverse of an affine matrix (last row 0 0 0 1); null when it cannot be inverted.</summary>
        public static float[] InvertAffine(float[] m)
        {
            double a = m[0], b = m[4], c = m[8], d = m[1], e = m[5], f = m[9], g = m[2], h = m[6], i = m[10];
            double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
            double det = a * A + b * B + c * C;
            if (Math.Abs(det) < 1e-12) return null;
            double inv = 1 / det;
            // rows of the inverse 3x3
            double r00 = A * inv, r01 = -(b * i - c * h) * inv, r02 = (b * f - c * e) * inv;
            double r10 = B * inv, r11 = (a * i - c * g) * inv, r12 = -(a * f - c * d) * inv;
            double r20 = C * inv, r21 = -(a * h - b * g) * inv, r22 = (a * e - b * d) * inv;
            double tx = m[12], ty = m[13], tz = m[14];
            var r = new float[16];
            r[0] = (float)r00; r[4] = (float)r01; r[8] = (float)r02;
            r[1] = (float)r10; r[5] = (float)r11; r[9] = (float)r12;
            r[2] = (float)r20; r[6] = (float)r21; r[10] = (float)r22;
            r[12] = (float)-(r00 * tx + r01 * ty + r02 * tz);
            r[13] = (float)-(r10 * tx + r11 * ty + r12 * tz);
            r[14] = (float)-(r20 * tx + r21 * ty + r22 * tz);
            r[15] = 1;
            return r;
        }

        public static float[] Translation(float x, float y, float z) => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1 };

        /// <summary>Largest absolute difference between two matrices' entries.</summary>
        public static float MaxDifference(float[] a, float[] b)
        {
            float d = 0;
            for (int k = 0; k < 16; k++) d = Math.Max(d, Math.Abs(a[k] - b[k]));
            return d;
        }

        public static void TransformPoint(float[] m, float x, float y, float z, out float ox, out float oy, out float oz)
        {
            ox = m[0] * x + m[4] * y + m[8] * z + m[12];
            oy = m[1] * x + m[5] * y + m[9] * z + m[13];
            oz = m[2] * x + m[6] * y + m[10] * z + m[14];
        }

        /// <summary>16 floats of a flat array (matrix number <paramref name="index"/>).</summary>
        public static float[] At(float[] flat, int index)
        {
            var m = new float[16];
            Array.Copy(flat, index * 16, m, 0, 16);
            return m;
        }
    }
}

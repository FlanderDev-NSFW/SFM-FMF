using System;

namespace FMF.Logic.Gltf
{
    /// <summary>
    /// A glTF document with its binary data, and the accessor reader (specification, "Accessors", "Sparse Accessors",
    /// "Data Alignment"): element stride from <c>byteStride</c> or tightly packed, matrix columns of 1- and 2-byte components
    /// padded to 4 bytes, normalized integers mapped to [0, 1] / [-1, 1], an accessor without a bufferView reads as zeros,
    /// sparse values replace the listed elements. Every read is bounds-checked and a bad one names the accessor.
    /// Buffers: buffer 0 without uri = the GLB's BIN chunk, <c>data:</c> URIs (base64), other URIs through the caller.
    /// Written from the specification. Verified: unit tests (strided, sparse, normalized, out-of-bounds cases; the installed
    /// Cosplay Loader packs).
    /// </summary>
    public sealed class GltfData
    {
        public GltfModel Model { get; }
        private readonly ArraySegment<byte>[] _buffers;

        private GltfData(GltfModel model, ArraySegment<byte>[] buffers)
        {
            Model = model;
            _buffers = buffers;
        }

        /// <param name="readUri">reads a buffer or image file next to the model (a relative uri), or null when only the GLB itself
        /// may be used</param>
        public static GltfData FromGlb(byte[] glb, Func<string, byte[]> readUri = null)
        {
            var file = GlbFile.Read(glb);
            return From(GltfModel.Parse(file.Json), file.Bin, readUri);
        }

        public static GltfData From(GltfModel model, ArraySegment<byte> bin, Func<string, byte[]> readUri = null)
        {
            var buffers = new ArraySegment<byte>[model.Buffers.Count];
            for (int i = 0; i < buffers.Length; i++)
            {
                var b = model.Buffers[i];
                ArraySegment<byte> data;
                if (b.Uri == null)
                {
                    if (i != 0) throw new GltfException("buffers[" + i + "] has no uri (only buffer 0 may use the GLB's binary chunk)");
                    data = bin;
                }
                else data = new ArraySegment<byte>(ReadUri(b.Uri, readUri, "buffers[" + i + "]"));
                if (data.Count < b.ByteLength)
                    throw new GltfException("buffers[" + i + "] should have " + b.ByteLength + " bytes, the data has " + data.Count);
                buffers[i] = data;
            }
            return new GltfData(model, buffers);
        }

        /// <summary>The accessor's elements as floats (count x components); normalized integers are mapped as the spec says,
        /// other integers are converted as they are.</summary>
        public float[] Floats(int accessor)
        {
            var a = Accessor(accessor);
            int comps = a.Components;
            var result = new float[(long)a.Count * comps];
            if (a.BufferView >= 0) Read(a, a.BufferView, a.ByteOffset, a.Count, (e, c, buf, at) => result[e * comps + c] = FloatAt(buf, at, a.ComponentType, a.Normalized));
            ApplySparse(a, accessor, (e, c, buf, at) => result[e * comps + c] = FloatAt(buf, at, a.ComponentType, a.Normalized));
            return result;
        }

        /// <summary>The accessor's elements as integers (indices, joints). A float or normalized accessor is refused.</summary>
        public int[] Ints(int accessor)
        {
            var a = Accessor(accessor);
            if (a.ComponentType == Gltf.Float || a.Normalized) throw new GltfException("accessors[" + accessor + "] holds " + (a.Normalized ? "normalized values" : "floats") + ", not whole numbers");
            int comps = a.Components;
            var result = new int[(long)a.Count * comps];
            if (a.BufferView >= 0) Read(a, a.BufferView, a.ByteOffset, a.Count, (e, c, buf, at) => result[e * comps + c] = IntAt(buf, at, a.ComponentType, accessor));
            ApplySparse(a, accessor, (e, c, buf, at) => result[e * comps + c] = IntAt(buf, at, a.ComponentType, accessor));
            return result;
        }

        /// <summary>An image's encoded bytes (PNG / JPEG) and its mime type.</summary>
        public byte[] ImageBytes(int image, Func<string, byte[]> readUri, out string mimeType)
        {
            if (image < 0 || image >= Model.Images.Count) throw new GltfException("images[" + image + "] does not exist");
            var img = Model.Images[image];
            mimeType = img.MimeType;
            if (img.BufferView >= 0)
            {
                var v = Model.BufferViews[img.BufferView];
                var buf = _buffers[v.Buffer];
                var bytes = new byte[v.ByteLength];
                Array.Copy(buf.Array, buf.Offset + v.ByteOffset, bytes, 0, v.ByteLength);
                return bytes;
            }
            if (img.Uri == null) throw new GltfException("images[" + image + "] has neither a bufferView nor a uri");
            return ReadUri(img.Uri, readUri, "images[" + image + "]");
        }

        private GltfAccessor Accessor(int index)
        {
            if (index < 0 || index >= Model.Accessors.Count) throw new GltfException("accessors[" + index + "] does not exist");
            return Model.Accessors[index];
        }

        private delegate void Put(int element, int component, byte[] buffer, int offset);

        /// <summary>Visits count elements of the accessor's layout stored in a bufferView, from a byte offset in it.</summary>
        private void Read(GltfAccessor a, int viewIndex, int byteOffset, int count, Put put, bool packed = false)
        {
            var view = Model.BufferViews[viewIndex];
            int size = Gltf.SizeOf(a.ComponentType);
            int columns, rows;
            switch (a.Type)
            {
                case "MAT2": columns = 2; rows = 2; break;
                case "MAT3": columns = 3; rows = 3; break;
                case "MAT4": columns = 4; rows = 4; break;
                default: columns = 1; rows = a.Components; break;
            }
            // Matrix columns start on 4-byte boundaries (MAT2 / MAT3 of bytes, MAT3 of shorts are padded).
            int columnStride = columns > 1 ? (rows * size + 3) & ~3 : rows * size;
            int elementSize = columnStride * columns;
            int stride = !packed && view.ByteStride != 0 ? view.ByteStride : elementSize;
            if (count == 0) return;
            long end = (long)byteOffset + (long)stride * (count - 1) + elementSize;
            if (byteOffset < 0 || end > view.ByteLength)
                throw new GltfException("accessor data (" + count + " x " + elementSize + " bytes from " + byteOffset + ", stride " + stride +
                                        ") runs past bufferViews[" + viewIndex + "] (" + view.ByteLength + " bytes)");
            var buf = _buffers[view.Buffer];
            byte[] bytes = buf.Array;
            int baseAt = buf.Offset + view.ByteOffset + byteOffset;
            for (int e = 0; e < count; e++)
            {
                int elementAt = baseAt + e * stride;
                for (int col = 0; col < columns; col++)
                    for (int r = 0; r < rows; r++)
                        put(e, col * rows + r, bytes, elementAt + col * columnStride + r * size);
            }
        }

        private void ApplySparse(GltfAccessor a, int accessor, Put put)
        {
            var s = a.Sparse;
            if (s == null) return;
            string at = "accessors[" + accessor + "].sparse";
            if (s.Count < 1 || s.Count > a.Count) throw new GltfException(at + ".count " + s.Count + " (the accessor has " + a.Count + " elements)");
            int isize = Gltf.SizeOf(s.IndicesComponentType);
            if (s.IndicesComponentType != Gltf.UnsignedByte && s.IndicesComponentType != Gltf.UnsignedShort && s.IndicesComponentType != Gltf.UnsignedInt)
                throw new GltfException(at + ".indices.componentType " + s.IndicesComponentType + " (must be an unsigned byte, short or int)");
            var iview = Model.BufferViews[s.IndicesView];
            if (s.IndicesOffset < 0 || (long)s.IndicesOffset + (long)isize * s.Count > iview.ByteLength)
                throw new GltfException(at + ".indices run past bufferViews[" + s.IndicesView + "]");
            var ibuf = _buffers[iview.Buffer];
            var targets = new int[s.Count];
            for (int i = 0; i < s.Count; i++)
            {
                int target = IntAt(ibuf.Array, ibuf.Offset + iview.ByteOffset + s.IndicesOffset + i * isize, s.IndicesComponentType, accessor);
                if (target < 0 || target >= a.Count) throw new GltfException(at + " replaces element " + target + ", but the accessor has " + a.Count);
                targets[i] = target;
            }
            // The values are tightly packed elements of the accessor's own type.
            Read(a, s.ValuesView, s.ValuesOffset, s.Count, (e, c, buf, offset) => put(targets[e], c, buf, offset), packed: true);
        }

        private static float FloatAt(byte[] b, int i, int componentType, bool normalized)
        {
            switch (componentType)
            {
                case Gltf.Float: return BitConverter.ToSingle(b, i);
                case Gltf.UnsignedByte: return normalized ? b[i] / 255f : b[i];
                case Gltf.Byte: return normalized ? Math.Max((sbyte)b[i] / 127f, -1f) : (sbyte)b[i];
                case Gltf.UnsignedShort: { int v = b[i] | b[i + 1] << 8; return normalized ? v / 65535f : v; }
                case Gltf.Short: { short v = (short)(b[i] | b[i + 1] << 8); return normalized ? Math.Max(v / 32767f, -1f) : v; }
                case Gltf.UnsignedInt: return GlbFile.U32(b, i);
                default: return 0;
            }
        }

        private static int IntAt(byte[] b, int i, int componentType, int accessor)
        {
            switch (componentType)
            {
                case Gltf.UnsignedByte: return b[i];
                case Gltf.Byte: return (sbyte)b[i];
                case Gltf.UnsignedShort: return b[i] | b[i + 1] << 8;
                case Gltf.Short: return (short)(b[i] | b[i + 1] << 8);
                case Gltf.UnsignedInt:
                {
                    uint v = GlbFile.U32(b, i);
                    if (v > int.MaxValue) throw new GltfException("accessors[" + accessor + "] holds the number " + v + ", too large");
                    return (int)v;
                }
                default: throw new GltfException("accessors[" + accessor + "]: component type " + componentType + " is not a whole number type");
            }
        }

        private static byte[] ReadUri(string uri, Func<string, byte[]> readUri, string at)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = uri.IndexOf(',');
                if (comma < 0 || !uri.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                    throw new GltfException(at + ": only base64 data URIs are supported");
                try { return Convert.FromBase64String(uri.Substring(comma + 1)); }
                catch (FormatException) { throw new GltfException(at + ": the data URI is not valid base64"); }
            }
            if (readUri == null) throw new GltfException(at + " points to the file '" + uri + "' (only data inside the .glb is read here)");
            string path = Uri.UnescapeDataString(uri);
            if (path.Contains("..") || System.IO.Path.IsPathRooted(path)) throw new GltfException(at + " points outside the model's folder ('" + uri + "')");
            return readUri(path) ?? throw new GltfException(at + ": '" + uri + "' not found");
        }
    }
}

using System;
using System.Text;

namespace FMF.Logic.Gltf
{
    /// <summary>What is wrong with a glTF file, said for a pack author (what and where).</summary>
    public sealed class GltfException : Exception
    {
        public GltfException(string message) : base(message) { }
    }

    /// <summary>
    /// The GLB container of glTF 2.0 (Khronos glTF 2.0 specification, "GLB File Format Specification"): a 12-byte header
    /// (magic "glTF", version 2, total length), then chunks of [length, type, data]; the first chunk is the JSON, an optional
    /// BIN chunk follows (buffer 0 when that buffer has no uri), chunks of other types are skipped as the spec asks.
    /// Written from the specification, not from any loader. Verified: unit tests (hand-built files, broken headers, the two
    /// installed Cosplay Loader packs).
    /// </summary>
    public sealed class GlbFile
    {
        public const uint Magic = 0x46546C67; // "glTF" little-endian
        private const uint JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;

        public string Json { get; private set; }

        /// <summary>The BIN chunk; empty when the file has none.</summary>
        public ArraySegment<byte> Bin { get; private set; }

        public static GlbFile Read(byte[] data)
        {
            if (data == null || data.Length < 20) throw new GltfException("not a GLB file (too short)");
            if (U32(data, 0) != Magic) throw new GltfException("not a GLB file (no 'glTF' header)");
            uint version = U32(data, 4);
            if (version != 2) throw new GltfException("GLB version " + version + " (only glTF 2.0 is supported)");
            long length = U32(data, 8);
            if (length > data.Length) throw new GltfException("the file is cut off (" + data.Length + " of " + length + " bytes)");

            var file = new GlbFile { Bin = new ArraySegment<byte>(Array.Empty<byte>()) };
            long at = 12;
            bool first = true;
            while (at + 8 <= length)
            {
                long chunkLength = U32(data, (int)at);
                uint type = U32(data, (int)at + 4);
                long start = at + 8;
                if (start + chunkLength > length) throw new GltfException("a chunk runs past the end of the file");
                if (first)
                {
                    if (type != JsonChunk) throw new GltfException("the first chunk is not the JSON");
                    // Padding is spaces (JSON whitespace); some exporters pad with zeros, and a BOM is not allowed but seen.
                    file.Json = Encoding.UTF8.GetString(data, (int)start, (int)chunkLength).TrimEnd('\0', ' ').TrimStart('﻿');
                }
                else if (type == BinChunk && file.Bin.Count == 0)
                {
                    file.Bin = new ArraySegment<byte>(data, (int)start, (int)chunkLength);
                }
                first = false;
                at = start + ((chunkLength + 3) & ~3L);
            }
            if (file.Json == null) throw new GltfException("no JSON chunk");
            return file;
        }

        internal static uint U32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
    }
}

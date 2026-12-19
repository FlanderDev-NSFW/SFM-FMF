using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using FMF.Logic.Core;
using FMF.Logic.Packs;

namespace FMF.Tests
{
    internal static partial class Program
    {
        /// <summary>
        /// FMF's test pack "fmf.test", made from code (nothing third-party): a ring around her Neck bone (bound to Neck with an identity
        /// inverse bind, so it sits in the bone's own frame), a 4x4 PNG texture, an item whose model is missing and one with a
        /// misspelled slot. <c>dotnet run -- --write-test-pack &lt;dir&gt;</c> writes it for a game copy.
        /// </summary>
        internal static void WriteTestPack(string dir, string[] joints = null, string extraItemJson = null)
        {
            Directory.CreateDirectory(Path.Combine(dir, "items"));
            Directory.CreateDirectory(Path.Combine(dir, "models"));
            Directory.CreateDirectory(Path.Combine(dir, "textures"));
            File.WriteAllText(Path.Combine(dir, "pack.json"),
                "{ \"format\": 1, \"id\": \"fmf.test\", \"name\": \"FMF test pack\", \"author\": \"FMF\", \"version\": \"1.0.0\", \"license\": \"MIT\",\n" +
                "  \"items\": [ { \"id\": \"ring\", \"name\": { \"en\": \"Test Ring\", \"ja\": \"テストリング\" }, \"slot\": \"Neck\", \"model\": \"models/ring.glb\",\n" +
                "    \"price\": 120, \"rank\": 2, \"bonuses\": { \"strange\": 1 },\n" +
                "    \"material\": { \"textures\": { \"_MainTex\": \"textures/ring.png\" }, \"colors\": { \"_Color\": [1, 0.35, 0.2, 1] } },\n" +
                "    \"connectors\": [ { \"id\": \"front\", \"name\": \"Ring\", \"bone\": \"Neck\", \"offset\": [0, 0.02, 0.06], \"capacity\": 2 } ] } ] }\n");
            File.WriteAllText(Path.Combine(dir, "items", "broken.json"), "{ \"id\": \"broken\", \"name\": \"Broken\", \"slot\": \"Neck\", \"model\": \"models/missing.glb\" }\n");
            File.WriteAllText(Path.Combine(dir, "items", "typo.json"), "{ \"id\": \"typo\", \"name\": \"Typo\", \"slot\": \"Nekc\", \"colour\": \"red\", \"model\": \"models/ring.glb\" }\n");
            if (extraItemJson != null) File.WriteAllText(Path.Combine(dir, "items", "extra.json"), extraItemJson);
            File.WriteAllBytes(Path.Combine(dir, "models", "ring.glb"), RingGlb(joints ?? new[] { "Neck" }));
            File.WriteAllBytes(Path.Combine(dir, "textures", "ring.png"), Png(4, 4, 230, 90, 60));
        }

        /// <summary>A band 4.5 cm in radius, 2.4 cm tall around the joint's own Y axis, 24 segments, UVs, all on joint 0.</summary>
        private static byte[] RingGlb(string[] joints)
        {
            const int seg = 24;
            var pos = new List<float>(); var uv = new List<float>(); var idx = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                double a = 2 * Math.PI * i / seg;
                float x = (float)(0.045 * Math.Cos(a)), z = (float)(0.045 * Math.Sin(a));
                pos.AddRange(new[] { x, -0.012f, z, x, 0.012f, z });
                uv.AddRange(new[] { i / (float)seg, 1f, i / (float)seg, 0f });
            }
            for (int i = 0; i < seg; i++)
            {
                int b = i * 2;
                idx.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            int n = pos.Count / 3;
            var g = new GlbBuilder();
            int pv = g.View(F32(pos.ToArray()));
            int uvv = g.View(F32(uv.ToArray()));
            int jv = g.View(U8(new int[n * 4]));
            var w = new float[n * 4];
            for (int v = 0; v < n; v++) w[v * 4] = 1;
            int wv = g.View(F32(w));
            int iv = g.View(U16(idx.ToArray()));
            var ibm = new List<float>();
            for (int j = 0; j < joints.Length; j++) ibm.AddRange(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 });
            int bv = g.View(F32(ibm.ToArray()));
            var nodes = new StringBuilder();
            for (int j = 0; j < joints.Length; j++) nodes.Append("{\"name\":\"").Append(joints[j]).Append("\"},");
            string jointList = string.Join(",", Enumerable.Range(0, joints.Length));
            return g.Build(
                "\"accessors\":[" +
                "{\"bufferView\":" + pv + ",\"componentType\":5126,\"count\":" + n + ",\"type\":\"VEC3\"}," +
                "{\"bufferView\":" + uvv + ",\"componentType\":5126,\"count\":" + n + ",\"type\":\"VEC2\"}," +
                "{\"bufferView\":" + jv + ",\"componentType\":5121,\"count\":" + n + ",\"type\":\"VEC4\"}," +
                "{\"bufferView\":" + wv + ",\"componentType\":5126,\"count\":" + n + ",\"type\":\"VEC4\"}," +
                "{\"bufferView\":" + iv + ",\"componentType\":5123,\"count\":" + idx.Count + ",\"type\":\"SCALAR\"}," +
                "{\"bufferView\":" + bv + ",\"componentType\":5126,\"count\":" + joints.Length + ",\"type\":\"MAT4\"}]," +
                "\"nodes\":[" + nodes + "{\"name\":\"Ring\",\"mesh\":0,\"skin\":0}]," +
                "\"skins\":[{\"joints\":[" + jointList + "],\"inverseBindMatrices\":5}]," +
                "\"meshes\":[{\"name\":\"Ring\",\"primitives\":[{\"attributes\":{\"POSITION\":0,\"TEXCOORD_0\":1,\"JOINTS_0\":2,\"WEIGHTS_0\":3},\"indices\":4}]}]");
        }

        /// <summary>A plain RGBA PNG of one colour (zlib via ZLibStream, CRC-32 by hand).</summary>
        private static byte[] Png(int w, int h, byte r, byte g, byte b)
        {
            var raw = new MemoryStream();
            for (int y = 0; y < h; y++) { raw.WriteByte(0); for (int x = 0; x < w; x++) raw.Write(new[] { r, g, b, (byte)255 }, 0, 4); }
            var z = new MemoryStream();
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) raw.WriteTo(zs);
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            void Chunk(string type, byte[] data)
            {
                var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); png.Write(len, 0, 4);
                var td = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
                png.Write(td, 0, td.Length);
                var crc = BitConverter.GetBytes(Crc32(td)); Array.Reverse(crc); png.Write(crc, 0, 4);
            }
            var ihdr = new byte[13];
            ihdr[3] = (byte)w; ihdr[7] = (byte)h; ihdr[8] = 8; ihdr[9] = 6;
            Chunk("IHDR", ihdr);
            Chunk("IDAT", z.ToArray());
            Chunk("IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        private static uint Crc32(byte[] data)
        {
            uint c = 0xFFFFFFFF;
            foreach (byte d in data)
            {
                c ^= d;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            return ~c;
        }

        private static readonly string[] GameSeries = { "GeneralHead", "GeneralUpperBody", "GeneralLeg", "GeneralGenital", "Sweater" };

        private static Pack ReadPack(string dir) => PackFormat.Read(dir, File.Exists, File.ReadAllBytes,
            d => Directory.Exists(d) ? Directory.GetFiles(d, "*.json") : Array.Empty<string>(), GameSeries, HerSkeleton.Set);

        private static void PackTests()
        {
            Console.WriteLine("Pack format");
            string root = Path.Combine(Path.GetTempPath(), "fmf-pack-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                WriteTestPack(Path.Combine(root, "good"));
                var pack = ReadPack(Path.Combine(root, "good"));
                var ring = pack.Items.FirstOrDefault(i => i.Def.Id == "fmf.test/ring");
                Check(pack.Id == "fmf.test" && pack.Name == "FMF test pack" && pack.Items.Count == 1 && ring != null, "the test pack reads: its good item loads, the two broken ones do not");
                Check(ring.Def.Name == "Test Ring" && ring.Def.Slot == Slot.Neck && ring.Series == "GeneralUpperBody" && ring.Def.Price == 120 && ring.Def.Rank == 2 && ring.StrangeBonus == 1 && ring.Def.Set == "FMF test pack",
                    "fields: English name, slot, default series for Neck, price, rank, bonus, set = pack name");
                Check(ring.Material != null && ring.Material.Shader == "Standard" && ring.Material.Textures["_MainTex"].EndsWith(Path.Combine("textures", "ring.png")) && ring.Material.Colors["_Color"][1] > 0.3f,
                    "material inline: Standard by default, texture path in the pack, colour");
                Check(ring.Def.Connectors.Count == 1 && ring.Def.Connectors[0].Id == "front" && ring.Def.Connectors[0].Bone == "Neck" && Math.Abs(ring.Def.Connectors[0].Z - 0.06f) < 1e-6f
                      && ring.Def.Connectors[0].Capacity == 2 && ring.Def.Connectors[0].Pull == FMF.Logic.Links.PullEffect.Body, "connectors: id, bone, offset, capacity; pull defaults to body");
                string report = PackFormat.Report(pack);
                Check(pack.Problems.Exists(p => p.Severity == Severity.Error && p.File == Path.Combine("items", "broken.json") && p.Field == "model" && p.Message.Contains("not found")),
                    "a missing model: error naming the file and field");
                Check(pack.Problems.Exists(p => p.Severity == Severity.Error && p.Field == "slot" && p.Message.StartsWith("'Nekc' is not a slot")) &&
                      pack.Problems.Exists(p => p.Severity == Severity.Warning && p.Field == "colour" && p.Message.Contains("a typo?")),
                    "a misspelled slot is an error, an unknown field a warning");

                var ja = PackFormat.Read(Path.Combine(root, "good"), File.Exists, File.ReadAllBytes, d => Directory.Exists(d) ? Directory.GetFiles(d, "*.json") : Array.Empty<string>(), GameSeries, HerSkeleton.Set, "ja");
                Check(ja.Items[0].Def.Name == "テストリング", "names follow the game's language when the pack has it");

                WriteTestPack(Path.Combine(root, "nobones"), joints: new[] { "Bone1" });
                Check(ReadPack(Path.Combine(root, "nobones")).Problems.Exists(p => p.Field == "model" && p.Message.StartsWith("none of the model's 1 joints")), "a model with none of her bone names: error");

                WriteTestPack(Path.Combine(root, "extra"), extraItemJson: "{ \"id\": \"guess\", \"model\": \"models/ring.glb\", \"material\": { \"textures\": { \"_MainTex\": \"../../outside.png\" } }, \"covers\": [\"chest\", \"knees\"], \"series\": \"Moon\", \"price\": -5, \"kind\": \"toy\" }");
                var ex = ReadPack(Path.Combine(root, "extra"));
                var exFile = Path.Combine("items", "extra.json");
                bool Has(string field, string text) => ex.Problems.Exists(p => p.File == exFile && p.Field == field && p.Message.Contains(text));
                Check(Has("material.textures._MainTex", "outside the pack") && Has("covers", "unknown: knees") && Has("series", "'Moon' is not one of the game's series")
                      && Has("price", "negative") && Has("kind", "only \"clothing\"") && Has("name", "missing"),
                    "a texture outside the pack, an unknown body part, an unknown series, a negative price, an unsupported kind, a missing name");

                File.WriteAllText(Path.Combine(root, "extra", "items", "extra.json"), "{ \"id\": \"guess\", \"name\": \"G\", \"model\": \"models/ring.glb\" }");
                var guessed = ReadPack(Path.Combine(root, "extra")).Items.FirstOrDefault(i => i.Def.Id == "fmf.test/guess");
                Check(guessed != null && guessed.SlotGuessed && guessed.Def.Slot == Slot.Neck && guessed.Series == "GeneralUpperBody", "no slot given: guessed from the model (Neck), with a warning");

                File.WriteAllText(Path.Combine(root, "extra", "items", "extra.json"), "{ \"id\": \"c\", \"name\": \"C\", \"slot\": \"Neck\", \"model\": \"models/ring.glb\", \"connectors\": [ " +
                    "{ \"id\": \"a\", \"bone\": \"Nekk\" }, { \"id\": \"b\", \"bone\": \"Neck\", \"offset\": [1, 2] }, { \"id\": \"c\", \"bone\": \"Neck\", \"pull\": \"tug\" }, " +
                    "{ \"id\": \"d#x\", \"bone\": \"Neck\" }, { \"id\": \"e\", \"bone\": \"Hand_L\", \"pull\": \"none\", \"colour\": 1 } ] }");
                var con = ReadPack(Path.Combine(root, "extra"));
                bool HasC(string field, string text) => con.Problems.Exists(p => p.Field == field && p.Message.Contains(text));
                var cItem = con.Items.FirstOrDefault(i => i.Def.Id == "fmf.test/c");
                Check(HasC("connectors[0].bone", "not one of her bones") && HasC("connectors[1].offset", "[x, y, z]") && HasC("connectors[2].pull", "one of body")
                      && HasC("connectors[3].id", "contains #") && HasC("connectors[4].colour", "a typo?"), "connectors: bad bone, offset, pull, id, unknown field named");
                Check(cItem == null, "connectors: an error leaves the item out (as every pack error)");

                Directory.CreateDirectory(Path.Combine(root, "empty"));
                Check(ReadPack(Path.Combine(root, "empty")).Problems.Single().Message == "no pack.json in the pack folder", "a folder without pack.json");
                Directory.CreateDirectory(Path.Combine(root, "badid"));
                File.WriteAllText(Path.Combine(root, "badid", "pack.json"), "{ \"format\": 1, \"id\": \"My Pack\" }");
                Check(ReadPack(Path.Combine(root, "badid")).Problems.Exists(p => p.Field == "id" && p.Severity == Severity.Error), "a pack id with spaces and capitals is refused");
                File.WriteAllText(Path.Combine(root, "badid", "pack.json"), "{ \"format\": 2, \"id\": \"ok\" }");
                Check(ReadPack(Path.Combine(root, "badid")).Problems.Exists(p => p.Field == "format" && p.Message.Contains("not supported")), "a newer format is refused");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}

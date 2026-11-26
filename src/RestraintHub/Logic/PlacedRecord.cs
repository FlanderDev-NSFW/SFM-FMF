using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RestraintHub.Logic
{
    /// <summary>One placed object: which placeable, on which map, where, and the mod's own data.</summary>
    public sealed class PlacedRecord
    {
        public string Kind;   // the placeable's id
        public string Stage;  // StageType name
        public readonly float[] Position = new float[3];
        public readonly float[] Rotation = { 0f, 0f, 0f, 1f }; // quaternion x, y, z, w
        public string Data = "";
    }
}

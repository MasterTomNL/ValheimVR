using UnityEngine;
using Valve.VR;

namespace ValheimVR
{
    internal static class VRMath
    {
        // OpenVR is right-handed (-Z forward); Unity is left-handed. Conjugate by diag(1,1,-1).
        public static Matrix4x4 ToMatrix(HmdMatrix34_t m)
        {
            var r = Matrix4x4.identity;
            r.m00 =  m.m0; r.m01 =  m.m1; r.m02 = -m.m2;  r.m03 =  m.m3;
            r.m10 =  m.m4; r.m11 =  m.m5; r.m12 = -m.m6;  r.m13 =  m.m7;
            r.m20 = -m.m8; r.m21 = -m.m9; r.m22 =  m.m10; r.m23 = -m.m11;
            return r;
        }

        public static Quaternion Rotation(Matrix4x4 m) { return Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1)); }

        public static Vector3 ToVector(HmdVector3_t v) { return new Vector3(v.v0, v.v1, -v.v2); }

        /// <summary>Angle in -180..180.</summary>
        public static float Signed(float deg) { deg %= 360f; if (deg > 180f) deg -= 360f; if (deg < -180f) deg += 360f; return deg; }
    }
}

using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// Simple procedural hand built from primitives. Fingers follow Valve Index finger tracking
    /// (SteamVR skeletal summary). Model space (right hand): fingers along +Z, palm faces -X, thumb on +Y.
    /// </summary>
    internal class VRHand : MonoBehaviour
    {
        bool left;
        Transform offset;
        readonly Transform[][] fingers = new Transform[5][];   // thumb, index, middle, ring, pinky; 3 joints each
        readonly float[] curl = new float[5];

        static Material skin;
        static readonly float[] MaxBend = { 80f, 95f, 70f };   // per joint at full curl

        public static VRHand Create(Transform parent, bool left)
        {
            var go = new GameObject(left ? "LeftHandModel" : "RightHandModel");
            go.transform.SetParent(parent, false);
            var h = go.AddComponent<VRHand>();
            h.left = left;
            h.Build();
            return h;
        }

        static Material Skin()
        {
            if (skin != null) return skin;
            // Valheim strips Unity's Standard shader, so try a few lit ones and fall back to an always-included unlit one.
            string[] names = { "Standard", "Legacy Shaders/Diffuse", "Mobile/Diffuse", "Hidden/Internal-Colored" };
            foreach (var n in names)
            {
                var sh = Shader.Find(n);
                if (sh == null || !sh.isSupported) continue;
                skin = new Material(sh);
                skin.color = new Color(0.86f, 0.68f, 0.55f);
                if (n == "Hidden/Internal-Colored") { skin.SetInt("_Cull", (int)CullMode.Back); skin.SetInt("_ZWrite", 1); }
                Plugin.Log.LogDebug("Hand shader: " + n);
                return skin;
            }
            Plugin.Log.LogWarning("No usable shader for hand models.");
            return null;
        }

        void Build()
        {
            float s = left ? -1f : 1f;   // mirror X for the left hand
            offset = new GameObject("Offset").transform;
            offset.SetParent(transform, false);

            // Palm: thin box, back of the hand towards +X (right hand)
            Part(PrimitiveType.Cube, offset, new Vector3(0.006f * s, 0f, 0f), Quaternion.identity, new Vector3(0.026f, 0.08f, 0.09f));

            // Fingers: index (top, next to the thumb) .. pinky (bottom)
            float[] fy = { 0.03f, 0.01f, -0.01f, -0.03f };
            float[] len = { 1f, 1.08f, 1f, 0.8f };
            for (int f = 0; f < 4; f++)
            {
                var root = new GameObject("Finger" + (f + 1)).transform;
                root.SetParent(offset, false);
                root.localPosition = new Vector3(0.004f * s, fy[f], 0.045f);
                fingers[f + 1] = Chain(root, new[] { 0.042f * len[f], 0.026f * len[f], 0.022f * len[f] }, 0.0085f);
            }

            // Thumb: from the side of the palm, angled forward/up and slightly across the palm
            var thumbRoot = new GameObject("Thumb").transform;
            thumbRoot.SetParent(offset, false);
            thumbRoot.localPosition = new Vector3(-0.006f * s, 0.035f, -0.02f);
            thumbRoot.localRotation = Quaternion.Euler(-35f, -25f * s, 0f);
            fingers[0] = Chain(thumbRoot, new[] { 0.038f, 0.03f, 0.024f }, 0.01f);
        }

        Transform[] Chain(Transform root, float[] lengths, float radius)
        {
            var joints = new Transform[lengths.Length];
            Transform parent = root;
            for (int i = 0; i < lengths.Length; i++)
            {
                var j = new GameObject("J" + i).transform;
                j.SetParent(parent, false);
                if (i > 0) j.localPosition = new Vector3(0f, 0f, lengths[i - 1]);
                // Unity capsule: height 2 along Y, radius 0.5 -> lay it along +Z
                Part(PrimitiveType.Capsule, j, new Vector3(0f, 0f, lengths[i] * 0.5f), Quaternion.Euler(90f, 0f, 0f),
                     new Vector3(radius * 2f, lengths[i] * 0.5f + radius, radius * 2f));
                joints[i] = j;
                parent = j;
                radius *= 0.92f;
            }
            return joints;
        }

        static void Part(PrimitiveType type, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var p = GameObject.CreatePrimitive(type);
            Destroy(p.GetComponent<Collider>());
            p.transform.SetParent(parent, false);
            p.transform.localPosition = pos;
            p.transform.localRotation = rot;
            p.transform.localScale = scale;
            var r = p.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            var m = Skin();
            if (m != null) r.sharedMaterial = m;
        }

        void LateUpdate()
        {
            // In game the character's own (IK-driven) hands are shown instead.
            // Menus: only if ShowHands (the laser is enough). In game: the character's own hands are used, unless
            // the body had to be hidden entirely (then these are the only hands you have).
            bool characterHands = Plugin.IKArms.Value && Plugin.ShowBody.Value && !VRBody.BodyHidden;
            bool fallback = VRBody.BodyHidden && !Plugin.HideBody.Value;   // torso trim impossible -> these are your only hands
            bool show = VRManager.InGame ? (fallback || ((!characterHands || Plugin.HideBody.Value) && Plugin.ShowHands.Value)) : Plugin.ShowHands.Value;
            if (offset.gameObject.activeSelf != show) offset.gameObject.SetActive(show);
            if (!show) return;

            offset.localPosition = Vector3.Scale(Plugin.HandPositionOffset.Value, new Vector3(left ? -1f : 1f, 1f, 1f));
            var e = Plugin.HandRotationOffset.Value;
            offset.localRotation = Quaternion.Euler(e.x, left ? -e.y : e.y, left ? -e.z : e.z);

            var src = left ? VRInput.LeftCurl : VRInput.RightCurl;
            bool valid = left ? VRInput.LeftSkeletonValid : VRInput.RightSkeletonValid;
            float k = 1f - Mathf.Exp(-Time.deltaTime * 20f);
            for (int f = 0; f < 5; f++)
            {
                float target = valid ? Mathf.Clamp01(src[f]) : 0.25f;   // relaxed pose without finger tracking
                curl[f] = Mathf.Lerp(curl[f], target, k);
                var chain = fingers[f];
                for (int j = 0; j < chain.Length; j++)
                {
                    float a = curl[f] * MaxBend[j];
                    // Fingers bend towards the palm (-X for the right hand) = rotation about Y; the thumb folds about X.
                    chain[j].localRotation = f == 0 ? Quaternion.Euler(a * 0.7f, 0f, 0f)
                                                    : Quaternion.Euler(0f, left ? a : -a, 0f);
                }
            }
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>Comfort vignette: darkens the edge of your view while the stick moves or turns you.</summary>
    internal static class VRComfort
    {
        static Transform ring;
        static Material mat;
        static float intensity;
        static Vector3 lastFeet;
        static bool haveLast;

        public static void Update(Player p, VRManager vr, float smoothTurnDegrees)
        {
            float strength = Plugin.Vignette.Value;
            if (strength <= 0f) { if (ring != null) ring.gameObject.SetActive(false); return; }
            if (ring == null) Build(vr.Head);

            float target = 0f;
            if (p != null)
            {
                // Artificial motion only: character speed (physically walking doesn't move the character).
                Vector3 feet = p.transform.position;
                if (haveLast && Time.deltaTime > 0f)
                {
                    Vector3 v = (feet - lastFeet) / Time.deltaTime; v.y *= 0.5f;
                    target = Mathf.Clamp01(v.magnitude / 6f);
                }
                lastFeet = feet; haveLast = true;
            }
            else haveLast = false;
            if (Time.deltaTime > 0f) target = Mathf.Max(target, Mathf.Clamp01(Mathf.Abs(smoothTurnDegrees) / Time.deltaTime / 90f));

            intensity = Mathf.MoveTowards(intensity, target * strength, Time.deltaTime * (target * strength > intensity ? 3f : 1.5f));
            bool on = intensity > 0.01f;
            ring.gameObject.SetActive(on);
            if (!on) return;
            // Shrink the clear centre as intensity rises.
            float open = Mathf.Lerp(1.6f, 0.4f, intensity);
            ring.localScale = new Vector3(open, open, 1f);
            mat.color = new Color(0f, 0f, 0f, Mathf.Clamp01(intensity * 1.4f));
        }

        static void Build(Transform head)
        {
            const int Seg = 48;
            var verts = new Vector3[Seg * 2];
            var cols = new Color[Seg * 2];
            var tris = new int[Seg * 6];
            for (int i = 0; i < Seg; i++)
            {
                float a = i * Mathf.PI * 2f / Seg;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                verts[i] = d * 0.5f;            // inner edge: transparent
                verts[i + Seg] = d * 6f;        // outer edge: far outside the field of view
                cols[i] = new Color(1f, 1f, 1f, 0f);
                cols[i + Seg] = Color.white;
                int n = (i + 1) % Seg, t = i * 6;
                tris[t] = i; tris[t + 1] = n; tris[t + 2] = i + Seg;
                tris[t + 3] = n; tris[t + 4] = n + Seg; tris[t + 5] = i + Seg;
            }
            var mesh = new Mesh { vertices = verts, colors = cols, triangles = tris };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);

            var go = new GameObject("VRVignette");
            ring = go.transform;
            ring.SetParent(head, false);
            ring.localPosition = new Vector3(0f, 0f, 0.3f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            mat = new Material(Shader.Find("UI/Default"));
            mat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            mat.SetInt("_Cull", (int)CullMode.Off);
            mat.renderQueue = 4500;
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
        }
    }
}
